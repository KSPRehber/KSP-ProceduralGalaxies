# Research: do other mods already fix the stock problems we found?

Written 2026-12-05 after the owner asked whether KSP Community Fixes (KSPCF) or another mod already fixes the stock
problems found in P4 and the looks phase, and whether our fixes clash with theirs. Sources:
- **KSPCF:** its source at master `011ed5d` (2026-11-14). The latest release is 1.41.1 (2026-06-08). Read in full:
  `MemoryLeaks.cs`, the patch list in README and `Settings.cfg`, and the changelog. The git history was used to date
  each fix.
- **Other mods:** the source of KSPLeakReducer, Kopernicus, RealAntennas, KSP Recall, Principia and TimeControl.
- **Stock code:** the ILSpy decompile of the 1.12.5 `Assembly-CSharp.dll`, cited `acs/File.cs:line` as in research 26.
- **Web:** web search for anything else.

This was read-only research: nothing was run in game and no KSP install was touched.

**Licences:**
- **KSPCF: MIT** (README, "License"). Its code could be reused with attribution, but nothing here needs it.
- **KSPLeakReducer: GPL-3.0.** **Kopernicus: LGPL-3.0.** **KSP Recall: SKL 1.0 / GPL-2.0.** Under our rule against
  copying GPL/LGPL code, these were read for behaviour only.

## Summary

| # | Problem | Fixed by another mod? | Clash with ours? | Recommendation |
|---|---|---|---|---|
| 1 | `CommNetVessel.OnDestroy` adds where it means remove | **Yes: KSPCF `MemoryLeaks`**, since 1.18.0 (2022-06-30), on by default. Also KSPLeakReducer (GPL, 2026). | **No.** KSPCF's prefix replaces the method, so stock's stray `Add` never runs. Our postfix still runs (Harmony always runs postfixes) and finds nothing to remove; a `Remove` with no match is silent. | **Keep ours as it is, always on.** No detection needed. It also covers RealAntennas, whose override calls stock's buggy method (§1.3). |
| 2 | Far vessels read as FLYING | **No.** KSPCF's `StickySplashedFixer` replaces `updateSituation` but keeps stock's rule: FLYING if `staticPressurekPa > 0`. | **No.** We fix the pressure the situation reads, so our fix works with stock's `updateSituation` and with KSPCF's. | **Keep ours.** |
| 3 | The 1× clock is wrong from ~2.75e11 s and stops at 2^48 s | **No.** Nothing changes how `Planetarium.FixedUpdate` adds time. | — | No change. Research 26's cap stands. |
| 4 | Map view jitters far from the origin after the active vessel is gone | **No.** Kopernicus sets the origin from doubles only on scene entry. KSPCF's line patches don't touch positions. Nobody re-centres the origin when there is no active vessel. | — | Our own fix is needed if we want one. |
| 5 | Restored ProtoVessels kept alive after a flight reload | **Nothing that matches.** Every leak KSPCF fixes goes through managed fields that our holder scan already walks, except its PQS coroutine fix, which holds only PQS objects. | — | Look at what our scan cannot see (§5.3). Test with KSPCF installed (§5.4). |

**Other overlaps (§6).** A text scan found where our patches and KSPCF's meet: `CommNetVessel.OnDestroy`,
`FlightDriver.Start`, `Game.Save` and several `FlightIntegrator` methods. On reading, none of them clash.

## 1. `CommNetVessel.OnDestroy` leak

### 1.1 Who fixes it

| Mod | Patch | Where | Since | Default | How |
|---|---|---|---|---|---|
| **KSPCF** | `MemoryLeaks` | `KSPCommunityFixes/Performance/MemoryLeaks.cs:54` registers it; the prefix is at `:580-587`. `Settings.cfg:432`. | 1.18.0, commit `68d7533` (2022-06-28). The leak issue is [#49](https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/49). | **On** (`MemoryLeaks = true`). `VersionMin` 1.12.0. | **A prefix that returns `false`**, so stock's method is skipped. It repeats stock's three statements with `Remove` in place of `Add`: `CommNetNetwork.Remove(comm)`; remove `OnNetworkInitialized`; remove `OnMapFocusChange` (its comment: "was "Add", typo I guess..."). |
| KSPCF (backstop) | `MemoryLeaks`, scene-unload sweep | `MemoryLeaks.cs:203-291`; `ShouldCleanType` `:356-359` | 1.18.0 | On | On every exit from the Space Center, Editor, Flight and Tracking Station scenes it removes any `GameEvents` entry whose owner is a destroyed object of a stock type, a `PartModule` or a `VesselModule`. A leaked `CommNetVessel` entry would go at the next scene change. Mid-scene parking is not covered by it, but the prefix above covers that. |
| KSPLeakReducer | `CommNetVesselLeakPatch` | `src/KSPLeakReducer/Patches/CommNetVesselLeakPatch.cs` | First commit 2026-05-17 (then named NoMoreLeaks); release 1.7.1 on 2026-06-19 | Always on | A prefix and a postfix, both `void`. Both remove every `OnNetworkInitialized` and `onPlanetariumTargetChanged` entry owned by the instance, by owner and by method name. GPL-3.0, one star, "AI-assisted". |
| RealAntennas | `RACommNetVessel.OnDestroy` override | `src/RealAntennasProject/RACommNetVessel.cs:108-119` (KSP-RO fork, 2026-11-30) | — | — | **Not a fix (§1.3).** |

### 1.2 Ours together with KSPCF
**Verified (code).**
- **What runs.** Harmony runs prefixes, then the original, then postfixes, whatever order the mods registered in.
  - KSPCF's prefix returns `false`, so stock's body (`acs/CommNet/CommNetVessel.cs:204-209`) does not run and its stray
    `Add` never happens.
  - Harmony's docs on a prefix that returns false: "Postfixes and Finalizers are not affected"
    ([Harmony: Prefix](https://harmony.pardeike.net/articles/patching-prefix.html)). So our postfix
    (`StockFixes/CommNetVesselLeak.cs`) still runs.
  - It calls `onPlanetariumTargetChanged.Remove(handler)` three times. After KSPCF there is nothing to remove.
- **Cost of a miss.** `EventData.Remove` scans the list backwards. On a miss it logs only when `GameEvents.debugEvents`
  is on (`acs/EventData.cs:81-145`). So a miss is silent and costs a few list scans per destroyed vessel.
- **Duplicates.** `EventData.Add` does not deduplicate (`acs/EventData.cs:37-80`), so a delegate can be in the list
  twice. Our loop removes up to three copies. KSPCF removes one, which is enough because its prefix stops the stray
  `Add`.
- **No transpiler.** Neither mod changes the method's body, so our postfix's assumption (the handler is the instance's
  own `OnMapFocusChange`) holds with either.
- **Load order does not matter.**
  - KSPCF applies its patches in ModuleManager's post-load callback, at the end of loading
    (`KSPCommunityFixes.cs:89-131`). Ours are applied earlier.
  - Postfixes still run after prefixes.
- **With KSPLeakReducer too.** Its prefix is `void` with no `ref` arguments. Harmony runs such side-effect-free
  prefixes even after another prefix returned `false`. All three mods only remove handlers, so any combination is safe.

### 1.3 RealAntennas does not fix it, and ours covers it
**Verified (code).** RealAntennas' override (`RACommNetVessel.cs:108-119`, the same in the older DRVeyl repo) does
three things in this order:
1. It removes `OnMapFocusChange`, which drops the Tracking Station subscription.
2. It calls `base.OnDestroy()`. That is stock's buggy method, which adds the handler again.
3. Then it removes the node.

So with RealAntennas alone the leak remains. Our patch is on `CommNetVessel.OnDestroy` itself, so it runs inside
`base.OnDestroy()` and removes the stray entry. RealAntennas does not override `OnMapFocusChange`, so stock's delegate
and ours point to the same method.

### 1.4 Recommendation
- **Keep ours, unconditionally.** It is harmless next to KSPCF and KSPLeakReducer. It protects players without them, or
  with `MemoryLeaks` turned off in KSPCF's settings, and it covers RealAntennas.
- **If we ever want to skip it when KSPCF's fix is active:** check at call time, not in `Prepare`, because KSPCF patches
  later.
  - The exact test is `Harmony.GetPatchInfo(AccessTools.Method(typeof(CommNetVessel), "OnDestroy"))?.Prefixes` with
    an owner equal to `"KSPCommunityFixes"`. That is KSPCF's Harmony ID (`KSPCommunityFixes.cs:57`).
  - Testing for the assembly (`AssemblyLoader.loadedAssemblies` containing `KSPCommunityFixes`) is weaker. The patch
    can be off in `Settings.cfg`, and the patch class `KSPCommunityFixes.Performance.MemoryLeaks` is internal.
- **One fix to our comment.** It says "Harmless if another mod already fixed it". That is right. It could also name
  KSPCF 1.18.0+ as the mod that does.

## 2. Far vessels read as FLYING

| Mod | Patch | Fixes it? | Notes |
|---|---|---|---|
| KSPCF | `StickySplashedFixer` (`BugFixes/StickySplashedFixer.cs:13, 24-81`; `Settings.cfg:95`, **on**; changelog 1.17.0) | **No** | A prefix returning `false` that replaces `Vessel.updateSituation`. It fixes a vessel that starts splashed staying SPLASHED, and SPLASHED overriding PRELAUNCH. It keeps stock's test, `staticPressurekPa > 0.0` → FLYING (`:51-54`; stock `acs/Vessel.cs:8397-8408`). |
| KSPCF | `FlightIntegratorPerf`, `FloatingOriginPerf`, `PackedPartsRotation` | No | None of them touches `Vessel.SetStaticPressureAndExternalTemp` or the pressure of unloaded vessels. Searched for `SetStaticPressureAndExternalTemp`, `staticPressurekPa`, `updateSituation`. |
| Kopernicus | `PreciseFlightFloatingOrigin` (`src/Kopernicus/RuntimeUtility/PreciseFloatingOrigin.cs:57-101`) | No | It moves the first origin of a flight scene to the focus vessel, computed in doubles. A vessel 1e13 m from the origin is still that far, so its float position and pressure reading are unchanged. We have our own version of this patch (`Physics/PreciseFloatingOrigin.cs`). |
| Any mod on GitHub | — | No | A GitHub code search for `SetStaticPressureAndExternalTemp` found only decompiles of stock. |

**Clash with KSPCF: none (Verified (code)).**
- Our postfix sets `staticPressurekPa` to 0 right after stock computes it, from `Vessel.Start` (`acs/Vessel.cs:3435`).
- `updateSituation` reads the value later, and KSPCF's replacement reads the same field the same way. So with KSPCF the
  vessel reads ORBITING as intended.

**Recommendation:** keep ours.

## 3. The 1× clock at very large UT

| Mod | What it does with time | Fixes it? |
|---|---|---|
| KSPCF `FixGetUnivseralTime` (`BugFixes/FixGetUnivseralTime.cs:14-24`; on; 1.30.0) | A prefix on `Planetarium.GetUniversalTime`. In the editor it returns the game's saved UT; elsewhere it returns `Planetarium.fetch.time`. | No (editor only) |
| KSPCF `TimeWarpOrbitShift` (on; 1.32.0) | Stops the active vessel's orbit shifting when warp is engaged under heavy CPU load. | No |
| Principia (MIT) | Reads stock UT: `Planetarium.GetUniversalTime()` and `Planetarium.fetch.fixedDeltaTime` in `ksp_plugin_adapter/ksp_plugin_adapter.cs`. Searching its repo found no call to `SetUniversalTime` or write to the clock. | No. It inherits stock's clock. |
| TimeControl (linuxgurugamer) | Changes warp rates and physics steps; no reference to `Planetarium` in its repo. | No |
| Kronometer, Kerbal Alarm Clock, calendar mods | Display only (research 26 §6). | No |

No mod was found that accumulates UT more precisely, by repo search or by web search.

**Recommendation:** none needed; research 26's 1e12 s cap stands.

## 4. Map view jitter far from the origin

**Background (Verified (code)).** Stock moves the floating origin only to the active vessel: `FloatingOrigin.FixedUpdate`
reads `FlightGlobals.ActiveVessel` (`acs/FloatingOrigin.cs:216-357`). When the only vessel is destroyed 1e13 m away,
the origin stays there. Unloaded vessels near Kerbin then get float transform positions about 1e13 m from the origin,
where a float is good only to about 1e6 m. Their map icons and CommNet line ends are drawn from those positions.

| Mod | Patch | Fixes it? | Why not |
|---|---|---|---|
| KSPCF | `OptimisedVectorLines` (`Performance/OptimisedVectorLines.cs`; `Settings.cfg:554`, on; 1.37.0) | No | It speeds up how orbit and CommNet lines are drawn: transpilers replacing camera projection calls. Its precision fix (`:45-65`, commit `312c73f` PR #414, not yet released) is for lines that cross the camera near plane. Input positions are unchanged. |
| KSPCF | `DisableMapUpdateInFlight` (on) | No | It skips `OrbitRendererBase.LateUpdate` while the map is hidden. |
| KSPCF | `FloatingOriginPerf` (on, KSP 1.12.3+) | No | It replaces `FloatingOrigin.setOffset` with a faster version that keeps stock's behaviour. Our `PreciseFloatingOrigin` only changes the argument passed to `SetOffset`, so it works on top of it. |
| Kopernicus (LGPL) | `PreciseKSCFloatingOrigin`, `PreciseFlightFloatingOrigin` (`RuntimeUtility/PreciseFloatingOrigin.cs`; `Injector.cs:276-280`) | No | They place the origin from doubles at the start of the KSC, Tracking Station, Editor, main menu and flight scenes. Nothing moves it later when there is no active vessel. Our mod already does the same as these in `Physics/PreciseFloatingOrigin.cs`, and does not run with Kopernicus. |
| Web | — | No | Searches turned up only general reports of map icons shaking ([forum thread 207784](https://forum.kerbalspaceprogram.com/topic/207784-ksp-map-icons-continually-shake-in-flight)) and interstellar issues in Kopernicus' thread, with no fix. |

**One unidentified lead.** Kopernicus' source skips its origin patches on "KSP Retooled 1.13.0", which "sets the
floating origin from double-precision positions by itself" (`Injector.cs:276`, CHANGELOG 257). It is built with
KSPModdingLibs' `KSP1Retooled.BuildTools` package ("Tools for developing mods for Kerbal Space Program and KSP
Retooled"). No public page for KSP Retooled was found.

**Recommendation:** if we want map view to be steady after the active vessel is gone, we need our own fix. For example,
on vessel destroyed with no active vessel left, move the origin, in doubles, to the focused body. Nobody else does
this.

## 5. The leak we could not locate

### 5.1 What we know
From `docs/looks-plan.md`, "Mono heap size":
- **When.** Only after an in-flight restore (`ProtoVessel.Load(flightState)`) followed by a flight reload or a scene
  change. In-flight re-skins without a reload leak nothing.
- **How much.** About 11 restored ProtoVessels and 2 parked Vessels stay alive per round, growing with rounds.
- **What clears it.** Loading a save.
- **What the holder scan finds.** No managed path to them. `LeakWatch.Holders` walked the static fields of non-system
  assemblies and every live MonoBehaviour and ScriptableObject, Unity's own types and UnityEvent listeners included.

### 5.2 KSPCF's leak list against these facts
Every fix in `MemoryLeaks.cs`, plus the related patches. In the "Path" column, **managed** means a chain of fields from
a static field or a live MonoBehaviour, which our scan walks. **Native** means Unity holds the reference outside
managed fields.

| KSPCF fix (MemoryLeaks.cs lines) | What holds what | Path | Our scan sees it? | Fits problem 5? |
|---|---|---|---|---|
| CommNetVessel typo (`:580-587`) | `onPlanetariumTargetChanged` → CommNetVessel → Vessel → ProtoVessel | managed (static) | Yes: this is how it was found | Already fixed by ours |
| Sweep of destroyed owners in `GameEvents` (`:203-291`) | any destroyed stock object, `PartModule` or `VesselModule` that is still subscribed | managed (static) | Yes | No: the scan would name the event |
| `PartSet` subscriptions (`:159-183`, `:713-733`); `PartSet` finalizer suppressed (`:573-578`) | `onPartResourceFlowStateChange/ModeChange` → PartSet → vessel, parts | managed (static) | Yes | No |
| `AlarmTypeManeuver` (`:185-201`) | `onManeuverAdded/Removed` → alarm | managed (static) | Yes | No |
| `MapView.OnEnterMapView/OnExitMapView` (`:293-295`) | static delegates → destroyed subscribers | managed (static) | Yes | No |
| MapView's anonymous delegate in `TimingManager` (`:296-311`; also KSPLeakReducer's `MapViewLeakPatch`, `timing5.onLateUpdate`) | `TimingManager` (lives across scenes) → closure → the old MapView, which "holds indirect references to every vessel" | managed (`TimingManager.Instance`, and a live MonoBehaviour) | Yes: delegate targets are walked | Unlikely: the scan would show it |
| `FlightDriver.FlightStateCache = null` on entering main menu, KSC, Tracking Station or Editor (`:564-571`) | static `Game` → `flightState.protoVessels`. `StartAndFocusVessel(Game, int)` stores the game passed (`acs/FlightDriver.cs:62, 1149-1156`) | managed (static) | Yes | Partly: it holds ProtoVessels and a save load replaces it. But it is a static field, so the scan would show it |
| `ProtoCrewMember.seat` and `KerbalRef` cleared (`:741-757`). KSPCF's comment: "ProtoCrewMembers will live until the next save game is loaded, so this can leak parts and vessels" | `HighLogic.CurrentGame` → roster → crew → InternalSeat or Kerbal → part → vessel → ProtoVessel | managed (static), about 9 steps deep | Yes, if the scan's depth limit allows about 10 steps | **"Until a save is loaded" matches.** But it needs crew spawned in an IVA (a loaded vessel), and restored vessels far away are not loaded |
| `FlightIntegrator.ActiveVesselFI` (`:789-796`) | static → last flight integrator → vessel | managed (static) | Yes | No |
| `EffectList.fxEnumerator` (`:759-768`) | static dictionary enumerator → parts | managed (static struct) | Yes | No |
| `PooledAudioSource.onRelease` (`:770-774`) | pool (lives across scenes) → delegate → part FX; also a `CheckEnd` coroutine on `HighLogic` (`acs/AudioMultiPooledFX.cs:140`) | managed, plus native while the sound plays | The pool yes, the coroutine no | No: loaded parts only, and the coroutine ends when the sound stops |
| `ProtoPartSnapshot.rootPartPrefab` and `attachNode.owner` (`:610-630`, issue #203); `Part.OnDestroy` clearing `protoPartSnapshot.partRef` (`:632-663`); `Vessel.Unload` clean-up (`:671-739`) | proto → dead part or clone; vessel → parts | managed, reverse direction | — | No: these keep parts alive from protos, not protos alive |
| Statics: `CraftSearch`, `EngineersReport`, `StronglyConnectedComponentFinder`, `AnalyticsUtil.vesselCrew`, `InventoryPanelController.Instance`, `EVAConstructionModeController.Instance`, `FuelFlowOverlay.instance` (`:313-327`, `:776-813`) | editor and UI statics | managed (static) | Yes | No |
| KSC vessel markers (`AnchoredDialog.Terminate`, `:823-827`; `BugFixes/KSCVesselMarkers.cs`, unreleased) | Space Center markers → Vessel | scene objects | Yes | No: Space Center only |
| `PQSCoroutineLeak` (`Performance/PQSCoroutineLeak.cs`, on, 1.21.0, [#85](https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/85)) | duplicate `PQS.UpdateSphere` coroutines that are never stopped | **native** (coroutine enumerators) | No | No: they hold the PQS, which lives forever anyway |

**Verdict:**
- No KSPCF fix explains a leak with no managed path. All but one are managed and our scan would have shown them; the one
  native case holds only PQS objects.
- KSPLeakReducer's list (`summaries/README.md`) is a subset of the same managed `GameEvents` and `TimingManager`
  leaks.
- The closest match to the clues is the crew-seat leak, because only a save load clears it. But the scan would see it
  unless its depth limit was below about 10.

### 5.3 What our scan cannot see
Read in `Diagnostics/LeakWatch.cs`, `Holders` and `Walk`.

1. **Coroutine iterators.**
   - Unity holds a running coroutine's enumerator natively. A MonoBehaviour has no managed field listing its
     coroutines. A suspended iterator keeps `this` and every local alive.
   - Stock starts coroutines on hosts that live across scenes: `HighLogic.fetch` (`acs/AudioMultiPooledFX.cs:140`,
     `acs/ShipConstruction.cs:2153`) and `CoroutineHost` objects. KSPCF does too: `FlightSceneLoadKraken`'s coroutine,
     off by default.
   - Our own hosts that live across scenes also run coroutines: `SwapTransaction` (`RunInTrackStation`,
     `BlockRevertIfNeeded`) and `TravelProbeHost` (`ApplySplit`).
2. **Static fields of closed generic types.**
   - `asm.GetTypes()` returns open definitions, and the scan skips types with `ContainsGenericParameters`. So
     instantiations such as `Smooth.Pools.ListPool<T>`, `Smooth.Slinq.Collections.Linked<T>.pool`,
     `UnityEngine.UI.ListPool<T>` or any `Singleton<T>.Instance` are never read.
   - The stock pools checked clear their items on release (e.g. `Linked<T>.TrimAndDispose` sets `value = default`).
3. **mscorlib and `System.*` statics.** These are skipped by name: the thread pool queue, `System.Threading.Timer`, task
   continuations, `SynchronizationContext` posts and AppDomain events.
4. **Thread stacks**, including the main thread's. Mono's Boehm collector scans stacks conservatively.
5. **Other fields of a class that implements the non-generic `ICollection`.** The scan walks its items and returns.
   This was the gap (2026-12-05): CommNet's `CommNode` is a `Dictionary<CommNode, CommLink>`, so its network (`Net`) and the
   callbacks bound to its `CommNetVessel` were never read. With KSPCF's PartSet leak (§5.2, `:159-183`) they explain the
   trip leak; see `docs/looks-plan.md`, "Mono heap size". The scan now walks those fields.
6. **Paths deeper than `maxDepth`.**

### 5.4 Suggested next steps (cheapest first)
1. **Re-run `/leak-holders` with a depth of at least 12, and add two roots:** `HighLogic.CurrentGame` and
   `FlightDriver.FlightStateCache`. Only a save load clears the leak, which points at something hanging off the `Game`.
2. **Run one round of `p4step2.py trips` in a copy of the test install with KSPCF.**
   - KSPCF logs `[KSPCF:MemoryLeaks] Leaving scene …, cleaned N memory leaks` on every scene exit.
     `LogDestroyedUnityObjectGameEventsLeaks` is on by default and names each callback it removes.
   - If the climb stops, the holder is one of §5.2's managed fixes.
3. **Check that every coroutine on our hosts that live across scenes ends after a reload**, and that none captures a
   `Game`, `FlightState` or ProtoVessel. This covers point 1 of §5.3.
4. **Take a Unity memory snapshot (already planned).** It records GC-handle roots, which include coroutine
   enumerators.

## 6. Other places where our patches meet KSPCF's

A text scan matched the stock methods we patch (`[HarmonyPatch]` in `src/`) against KSPCF's `AddPatch` calls. Each
match was then read.

| Stock method | Ours | KSPCF | Verdict |
|---|---|---|---|
| `CommNetVessel.OnDestroy` | postfix | `MemoryLeaks` prefix, replaces the method | Compatible (§1) |
| `FlightDriver.Start` | transpiler that redirects `FloatingOrigin.SetOffset` (`Physics/PreciseFloatingOrigin.cs:268-276`) | `FlightSceneLoadKraken`: a `void` prefix that starts a coroutine on `HighLogic`. Off by default; superseded by `PartStartStability` | Compatible: the prefix does not touch the method body |
| `Game.Save(ConfigNode)` | prefix and finalizer that record which game is saving (`Persistence/VbidStamping.cs:425-436`) | `ModUpgradePipeline` postfix that adds version values to the root node | Compatible: they do separate things |
| `FlightIntegrator.Setup` / `ThermoPrecalculate` | set the static `FlightIntegrator.sunBody` to the vessel's star (`Stars/ActiveStar.cs:210-227`) | `FlightIntegratorPerf` (on, KSP 1.12.3+) replaces other FI methods: `Integrate`, `UpdateAerodynamics`, occlusion, `PrecalcRadiation`, `GetSunArea` | Compatible as read: KSPCF uses `fi.sunVector`, which stock's `CalculateSunBodyFlux` computes from `sunBody` (`acs/FlightIntegrator.cs:1803-1862`). KSPCF does not replace that method. Worth one in-game check of solar flux with KSPCF installed |
| `Vessel.updateSituation` | — (we fix its input) | `StickySplashedFixer` replaces it | Compatible (§2) |
| `Vessel.Unload` | — | `MemoryLeaks` postfix clears `rootPart`, `referenceTransformPart`, `resourcePartSet`, `crossfeedSets`, `dockingPorts` | Our code outside `Dev/` reads none of these |
| `FlightGlobals.RemoveVessel` | — (parking calls it) | `KSCVesselMarkers` postfix, unreleased | Returns at once outside the Space Center |
| `CommNetNetwork.Update` | — (`InFlightReskin.ResetCommNet` calls `CommNetNetwork.Reset()`) | `CommNetThrottling` (on) replaces `Update`, rebuilding at most every 2.5 game seconds unless the network is dirty or a rebuild is queued | Expected to be fine: `ResetNetwork` builds a new network and re-adds every node (`acs/CommNet/CommNetNetwork.cs:414-418`), which should mark it dirty. A test of CommNet occlusion right after a re-skin could see up to 2.5 s delay if it does not |

## Sources and method

**KSPCF** ([repo](https://github.com/KSPModdingLibs/KSPCommunityFixes), master `011ed5d`, cloned and read):
- `KSPCommunityFixes/Performance/MemoryLeaks.cs`, `BugFixes/StickySplashedFixer.cs`, `BugFixes/FixGetUnivseralTime.cs`,
  `BugFixes/KSCVesselMarkers.cs`, `Performance/PQSCoroutineLeak.cs`, `Performance/OptimisedVectorLines.cs`,
  `Performance/DisableMapUpdateInFlight.cs`, `Performance/FloatingOriginPerf.cs`, `Performance/CommNetThrottling.cs`,
  `Performance/FlightIntegratorPerf.cs`, `KSPCommunityFixes.cs`, `GameData/KSPCommunityFixes/Settings.cfg`,
  `README.md`, `CHANGELOG.md`.
- Dates come from `git log -S` and the first tag containing each commit.
- Issues: [#49 KSP memory leaks](https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/49),
  [#85 PQS coroutines](https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/85),
  [#203 attach nodes](https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/203),
  [#204 modded handlers](https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/204),
  [PR #215 more memory leaks](https://github.com/KSPModdingLibs/KSPCommunityFixes/pull/215).

**Other mods:**
- **KSPLeakReducer:** [repo](https://github.com/appaKappaK/KSPLeakReducer), `c94649c`, GPL-3.0. Read for behaviour
  only: README, `summaries/README.md`, `CHANGELOG.md`, `Patches/CommNetVesselLeakPatch.cs`, `MapViewLeakPatch.cs`,
  `SpaceTrackingLeakPatch.cs`, `EventCleanup.cs`.
- **RealAntennas:** [KSP-RO/RealAntennas](https://github.com/KSP-RO/RealAntennas), `71da20a`,
  `src/RealAntennasProject/RACommNetVessel.cs`. The older [DRVeyl/RealAntennas](https://github.com/DRVeyl/RealAntennas)
  is the same.
- **Kopernicus:** [Kopernicus/Kopernicus](https://github.com/Kopernicus/Kopernicus), `99c7af2`, LGPL-3.0. Read for
  behaviour only: `src/Kopernicus/RuntimeUtility/PreciseFloatingOrigin.cs`, `Injector.cs`, `CHANGELOG.md`. A search for
  pressure, situation, CommNet and clock code found nothing else relevant.
- **KSP Recall:** [net-lisias-ksp/KSP-Recall](https://github.com/net-lisias-ksp/KSP-Recall), README fix list. It
  covers heading drift, resource and cost refunds, and editor attach issues; none of the five problems.
- **Principia:** [mockingbirdnest/Principia](https://github.com/mockingbirdnest/Principia), a GitHub code search of
  `ksp_plugin_adapter`.
- **TimeControl:** [linuxgurugamer/TimeControl](https://github.com/linuxgurugamer/TimeControl), a GitHub code search.

**Other sources:**
- **Harmony:** [Patching: Prefix](https://harmony.pardeike.net/articles/patching-prefix.html), for what a prefix
  returning false skips.
- **GitHub code search** across all public repos for `onPlanetariumTargetChanged` and
  `SetStaticPressureAndExternalTemp`.
- **Web search** for time-warp precision fixes, map jitter far from the origin, and "KSP Retooled". Results were
  general; the one useful hit is the forum thread in §4. The forum itself was not read beyond search snippets.

**Stock code:** `acs/` as in research 26: `CommNet/CommNetVessel.cs`, `EventData.cs`, `FlightDriver.cs`, `Vessel.cs`,
`FloatingOrigin.cs`, `FlightIntegrator.cs`, `CommNet/CommNetNetwork.cs`, `AudioMultiPooledFX.cs`, `ProtoCrewMember.cs`,
`CoroutineHost.cs`, `Smooth.Slinq.Collections/Linked.cs`.

**Labels:** as in research 26. Everything here is **Verified (code)** unless it says "expected" or "unlikely"; nothing
was tested in game.
