# M2 §5: where the pool slots leak into home-system gameplay

> Written for M2 (2026-11-30) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll` (not in the repo; regenerate with `ilspycmd -p`). Patches: `src/ProceduralGalaxies/Stars/HomeSystemGuards.cs`, verified in game (docs/m2-plan.md §5).

Source: ILSpy decompile of KSP 1.12.5 (`scratchpad/acs/`). File:line refers to that tree. Mod code is in
`src/ProceduralGalaxies/`. Proposed patches: `src/ProceduralGalaxies/Stars/HomeSystemGuards.cs` (not built).

## 0. Headline

- Research 11 §4.4 named three leaks. Two are real: `GetSolarExtents` and Sentinel. The comet one is not.
- **The bigger leak it missed is contract target choice.**
  - Almost every stock and FinePrint contract picks its body from `ProgressUtilities.GetBodiesProgress` (over
    `FlightGlobals.Bodies`) or from `GetNextUnreached` (a walk down Kerbol's `orbitingBodies`).
  - After one foreign visit, the slots are "reached" for good. Home contracts can then target them, **including
    while they are hidden** (SOI 0, inactive).
- **Hidden slots leak today, in four places:**
  - Sentinel's inner/outer search (`FlightGlobals.Bodies` + `referenceBody == Kerbol`; `Hide()` keeps the orbit);
  - `GetBodiesProgress` (once a slot is reached);
  - `Contract.GetBodies_*` (`PSystemManager.localBodies`);
  - a few count-only effects.
- **Comets: no leak.**
  - `GetCometPerturber` takes the first body with `isCometPerturber`. `PoolInjector.cs:242` clears that flag on the
    slots, and they sit after every stock body.
  - Its `GetMidSystemPlanet` fallback runs only when `FlightGlobals.fetch == null`. It would also throw on Kerbol's
    null `orbit`.

## 1. Leak table

Severity: H = breaks normal play, M = needs a specific setup, L = cosmetic or counts only, none = not a leak.
"Shown" and "Hidden" give the slot states in which the leak happens.

### 1.1 Contracts and Sentinel (patched)

| # | Site | What goes wrong | Shown | Hidden | Sev |
|---|---|---|---|---|---|
| 1 | `FinePrint.Utilities/CelestialUtilities.cs:1194-1239` `GetSolarExtents`: max `ApR` over `Planetarium.fetch.Sun.orbitingBodies` | Returns about 1e13 m (the ProxyStar's ApR). | yes | no | **H** |
| 1a | `FinePrint.Utilities/OrbitUtilities.cs:591-607` `GenerateApsides`: for a Sun-centred orbit the max apsis is `GetSolarExtents()`, and both apsides are drawn uniformly from [min, max] | Solar-orbit contracts ask for orbits around 5e12 m. Reached through `GenerateOrbit:269`, called from `SatelliteContract.cs:633` (Sun added at `:229-240`), `OrbitalConstructionContract.cs:387,610,790`, `VesselRepairContract.cs:575,818,1396`, `RecoverAsset.cs:2263`. `ValidateOrbit:300` regenerates bad saved orbits through it (`SpecificOrbitParameter.cs:694`). | yes | no | **H** |
| 1b | `SentinelMission/SentinelUtilities.cs:707-733` `GetMinimumOrbitalSpeed(Sun)` = √(GM / `GetSolarExtents`) → `GetRetrogradeBurnAllowance:740` → `SentinelScenario.cs:890` | Retrograde kicks on Sentinel asteroids get far larger, so asteroid orbits become much more eccentric. | yes | no | M |
| 2 | `ProgressUtilities.cs:415/521/614` `GetBodiesProgress`: defaults to `FlightGlobals.Bodies` (`:432,538,631`) and filters by progress | Once a slot is reached (`ProgressTracking.cs:283-288` builds a node for every `FlightGlobals.Bodies` entry; the `CelestialBodySubtree` constructor sets `body.progressTree`), home contracts can target it. The slot may be hidden or reskinned when the player gets there: an impossible or wrong contract. Callers: `CollectScience.cs:340,386,474,552`; `PlantFlag.cs:263,402`; `GrandTour.cs:953,1000`; `PartTest.cs:1138,1173`; `RecoverAsset.cs:1831,1866`; `VesselRepair:191`; `OrbitalConstruction:139`; `RoverConstruction:161,615`; FinePrint `Station:56`, `ISRU:146`, `Tourism:1175`, `Survey:144`, `ARM:212,317`, `Base:244`, `Satellite:166`, `Exploration:1486`, `CometSample:549`; Serenity `DeployedScience:321`, `ROCScienceArm:447`, `ROCScienceRetrieval:372`. | yes | **yes** | **H** after the first foreign visit |
| 3 | `ProgressUtilities.cs:707-911` `GetNextUnreached`: depth-first walk from `Sun.orbitingBodies` (`:729-740`), children pushed at `:864-877`, sorted by `RecoveryValue` | The shown ProxyStar and its planet are unreached children of Kerbol. Exploration contracts offer "fly by PGSlot00" (`ExplorationContract.cs:2250-2262`; its Sun filter tests `!= Planetarium.fetch.Sun` and lets the ProxyStar through). Satellite `:181`, Base `:302,361`, Station `:68,94`, ARM `:352`, ISRU `:172,199`, Survey `:159`, PartTest `:1154` do the same. The ProxyStar copies Kerbol's `RecoveryValue`, which sets where it falls in the walk. | yes | no | **H** |
| 4 | `SentinelUtilities.cs:374-467` `FindInnerAndOuterBodies(double SMA)`: dictionary of `FlightGlobals.Bodies` with `referenceBody == Sun`, keyed by SMA; bracket search at `:420-446` | The ProxyStar (SMA 1e13) is always in the list, because `Hide()` (`BodyReskinner.cs:742-787`) leaves its orbit and `referenceBody`. A Sentinel beyond Eeloo gets ProxyStar as outer body; `SentinelAsteroidOrbit` (`SentinelScenario.cs:850-869`) then spawns asteroids at 1e13 m ±10%, and `SentinelParameter` records it (`:326`). Without the slot, stock throws `ArgumentOutOfRangeException` at `list[j+1]` for SMA ≥ outermost planet. Callers: `SentinelCanScan:358`, the Orbit and Vessel overloads `:542,626`, `SentinelScenario.cs:294,854`, `SentinelModule.cs:21,104`, `SentinelContract.cs:525`. | yes | **yes** | M |
| 5 | `Contracts/Contract.cs:3949` `GetBodies_Reached` (and `GetBodies`, `_NotReached`, `_InComplete`, `_Complete` at `:3862,4049,4149,4249`, over `PSystemManager.Instance.localBodies`; tree-based overloads at `:4519,4687,4810,5000`) | Exceptional Sentinel (`SentinelContract.cs:170-187`) keeps reached bodies with `referenceBody == Sun`, so a reached ProxyStar becomes the focus: inner = Eeloo, outer = ProxyStar (`:504-525`). The other helpers have no stock caller; contract mods use them. | yes | **yes** | M after a visit |
| 6 | `CelestialUtilities.cs:297-327` `ChildrenOf` (recursive, live `orbitingBodies`); `GrandTour.cs:1376-1406,1440-1520` | A Kerbol-focused fly-by Grand Tour includes the ProxyStar and its planet. `GetFocusedChallenges` scans `FlightGlobals.Bodies`, so a slot with two or more children (later layouts) becomes a tour focus. | yes | no (children removed on hide) | M |

### 1.2 Comets (not a leak)

| # | Site | Why it does not leak | Sev |
|---|---|---|---|
| 7 | `FlightGlobals.cs:4689-4800` `GetCometPerturber`, `:4802-4880` `GetMidSystemPlanet`; `CometOrbitType.cs:126-133` | The first `isCometPerturber` body wins; slots have the flag false (`PoolInjector.cs:242`) and higher indices. The fallback runs only when `fetch == null`, and it reads `Bodies[0].orbit.referenceBody` on Kerbol, whose `orbit` is null (`CelestialBody.cs:363-386`). Since stock comets work, a stock body must be flagged (M1-VERIFY: print `GetCometPerturber().bodyName`; probably Jool, as the stock `CometDefs.cfg` aphelion factors suggest). | none |

### 1.3 Left alone (UI, counts, edge cases)

| # | Site | What goes wrong | Shown | Hidden | Sev |
|---|---|---|---|---|---|
| 8 | `ProgressUtilities.cs:1070-1100` `GetProgressLevel` | Counts reached slots. Shifts the rendezvous unlock (`ExplorationContract.cs:1050`), `RecoverAsset.cs:1327` and Survey difficulty `:62,1880`. Arguably correct: the player did go there. | — | yes | L |
| 9 | `ExplorationContract.cs:1489` | `reached ≥ FlightGlobals.Bodies.Count / 2`: the slots raise the threshold from 8 to 9 bodies. | yes | yes | L |
| 10 | `CelestialUtilities.cs:833-868` `PlanetScienceRanking` | Max `RecoveryValue` over all bodies. The slots copy stock values (`PoolInjector.cs:250,320-330`), so nothing changes today. It will change if the reskinner ever sets `RecoveryValue` above the stock maximum. | yes | yes | L (watch) |
| 11 | `PartTest.cs:1086,1178` | With `useProgressForBodies = False` the destination list is all of `FlightGlobals.Bodies`. The only stock users are `launchClamp1.cfg` and `launchEscapeSystem/part.cfg`; their `_NotHome` situation mask is 0, so a slot gets no situation. | yes | yes | L |
| 12 | `TransferTypeSimple.cs:3575-3639` maneuver planner | Siblings are added with no `isStar` check, so from Kerbin or Kerbol orbit the ProxyStar is offered as a transfer target. UI only. | yes | no | L |
| 13 | `AlarmTypeTransferWindow.cs:66-99,180` | The source list skips stars and parents with ≤1 child, so it is clean. The target list may offer the ProxyStar from Kerbol's children. | yes | no | L |
| 14 | `DeltaVAppSituation.cs:272-299` | The body dropdown lists every `FlightGlobals.Bodies` entry, hidden slots included. It is mapped by index, so filtering it needs index remapping. | yes | yes | L |
| 15 | `MissionOrbit.cs:848-862`, `TestOrbitParams.cs:548-562` | Max child radius of a body. Making History missions only, and no system is materialized there. | — | — | none |
| 16 | `ContractSystem.cs:2746-2960` | A weight per body name, slots included. Harmless unless a slot is chosen. | — | — | none |
| 17 | `GetNeighbors` `CelestialUtilities.cs:170-295` (`BaseContract.cs:488`, `ISRUContract.cs:315`) | Parent plus children of an already-chosen target. Clean once #2 and #3 filter the inputs. | — | — | none |
| 18 | `ScenarioDiscoverableObjects.cs:614-639,717-728` | Home asteroids and comets use `GetHomeBody` / `CalculateHomeOrbit`. | — | — | none |

## 2. What the file patches (all Harmony; each catches, warns once and falls back to stock)

All patches are gated by `HomeSystemGuards.Enabled` (a dev switch, default true). Pool bodies are identified with
`PoolRegistry.IsPoolBody`. Targets are resolved in `Prepare()` with exact parameter types, so a missing method only
skips its own patch, with a warning; it does not abort `PatchAll`. The patched methods have no callers outside
contract and Sentinel code (grep over the whole decompile), so the blast radius is limited to contracts and Sentinel.

| Patch | Kind | Fixes |
|---|---|---|
| `CelestialUtilities.GetSolarExtents()` | prefix: same loop without slots; runs stock when no slot is a child | #1, 1a, 1b |
| `SentinelUtilities.FindInnerAndOuterBodies(double, out, out)` | prefix: same search without slots | #4 (shown and hidden). One deliberate change: for SMA ≥ outermost planet, stock throws; the prefix returns stock's own fall-through answer (false, Kerbol, outermost planet). All callers handle false. |
| `ProgressUtilities.GetBodiesProgress`, the 3 base overloads (the other 3 delegate to them) | postfix `RemoveAll` on the new list | #2 |
| `ProgressUtilities.GetNextUnreached(int, MannedStatus, Func)` | prefix wraps `where` to reject slots, so `count` is still filled by the next real body (the 2-argument overload delegates) | #3 |
| `Contract.GetBodies*`, 9 overloads (the static methods returning `List<CelestialBody>` with those names) | postfix `RemoveAll` | #5 |
| `CelestialUtilities.ChildrenOf(CelestialBody)` | postfix `RemoveAll` (a slot's own children too) | #6 |

Policy implied: **no contract or Sentinel target is ever a pool body, in either system.** Whether foreign systems get
contracts is still the owner's open question (m2-plan). These filters are the place to relax it later. For example,
allow slots when `ActiveStar.StarOf(contextBody)` is the ProxyStar.

## 3. How to test each patch in game

Setup: a career save, Debug Toolbar (Alt+F12) → Contracts (generate and list).

- Run each check with `HomeSystemGuards.Enabled = true` and again with `false`. A tiny bridge route would be enough:
  `POST /home-guards {on}`, plus `Hits` in `pg /status`. This was not added; AgentBridgeHost is outside this task.
- KSP.log shows `[ProceduralGalaxies] Home guard: kept pool bodies out of <site>` the first time each guard acts.

1. **GetSolarExtents.**
   - Steps: materialize a system (`pg /materialize`), then evaluate `CelestialUtilities.GetSolarExtents()`.
   - Expected: about 1.13e11 m (Eeloo ApR). Guard off: about 1e13.
   - Then force Satellite contracts with a Sun target (career with Sun orbit done). Every offered solar orbit has
     ApR ≤ about 1.13e11.
2. **Sentinel.**
   - Steps: with the slots hidden, call `FindInnerAndOuterBodies(1.0e11, out i, out o)`.
   - Expected: false, (Sun, Eeloo). Guard off: true, (Eeloo, PGSlot00).
   - Check `2.0e10` still returns (Kerbin, Duna).
   - Put a Sentinel probe in solar orbit beyond Eeloo. Its part menu shows it cannot scan, and no asteroid appears
     near 1e13 m.
3. **GetBodiesProgress.**
   - Steps: `pg /orbit-planet-slot` so PGSlot01 (and PGSlot00) become reached, then `pg /restore` home.
   - Check that `ProgressTracking.Instance.NodeReached("PGSlot01")` is true (M1-VERIFY in the file).
   - Generate 20+ contracts of each type. Expected: none name a slot. Check Mission Control, and grep the
     persistent.sfs CONTRACT nodes for `PGSlot` or body indices 17 and 18.
   - Guard off: Collect Science, Plant Flag or Exploration contracts for the slot appear.
4. **GetNextUnreached.**
   - Steps: early career with a system shown. `ProgressUtilities.GetNextUnreached(6)` contains no slot. Guard off:
     PGSlot00 appears.
   - Generate Exploration contracts: no "fly by" offer for the ProxyStar.
5. **Contract.GetBodies_Reached.**
   - Steps: after step 3, invoke it by reflection with (true, false). Expected: no slot.
   - Generate Exceptional Sentinel contracts (needs a Sun orbit done) until the focus varies. It is never the ProxyStar.
6. **ChildrenOf.**
   - Steps: with a system shown, `CelestialUtilities.ChildrenOf(Planetarium.fetch.Sun)` lists no slot.
   - Generate Grand Tour contracts: no target is a slot.

Regression check: with no system materialized and nothing reached, the generated contract mix and Sentinel behaviour
match stock. The only difference left is that a Sentinel beyond Eeloo returns "cannot scan" instead of throwing.

## 4. Notes for the owner and the M2 plan

- Fix research 11 §4.4: the comet perturber is not affected (row 7), and add contract target choice (rows 2, 3, 5, 6).
- **Progress is keyed by slot name.** "Reached", World-First rewards and kerbal flight-log XP for PGSlot01 are shared
  by every foreign planet that slot ever shows. The first visit to any foreign system pays them once. Not a home leak,
  but it needs a design decision, probably with the "contracts in foreign systems" question.
- **Already-offered or accepted contracts** that reference a slot (generated before this patch) are not touched.
- The ProgressTracking body tree includes the slots only if they were shown when the scenario linked it
  (`CelestialBodySubtree.LinkBodyHome`, `CelestialBodySubtree.cs:222-379`). Its only consumers are the
  `Contract.GetBodies*` tree helpers, which are patched.
