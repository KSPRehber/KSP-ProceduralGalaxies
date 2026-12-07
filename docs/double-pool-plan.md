# Double pool plan: two generated systems loaded at once

> **Status (2026-12-06): owner said "We may begin now" and accepted the recommended answers to §8 ("All good"). Steps
> 0–5 and 4b are built and checked in game (`dpool.py migrate load-ts light where load map trips`, `tslist.py`,
> `p4step2.py` 148/148). Step 6: memory, trips, career and frame time measured in game (§7, "Step 6 measured in game"); EVE and
> Scatterer checks still to run. Step 7 (split preload): built, run and tuned in game (§7, "Step 7 as built", "Step 7 measured and tuned in game").**
> Earlier (2026-12-05): design note for owner review. Owner idea (2026-12-05): "what if we double
> loaded planets from 40 to 80, load one in one place, load second in the other group?" Written from the code on
> `p5-plan` (2774c6e), `docs/how-it-works.md`, `docs/p4-plan.md`, research 17 and 25, the P3 and P5 results, and the
> Almost-Stock `KSP.log` of 2026-12-05. File references are to `src/ProceduralGalaxies/` unless another root is named.
> Anything not confirmed in code or in game is marked UNVERIFIED.

**Short version.**
- **Layout:** 80 slots: today's 40 (group 0) plus a mirror (group 1, `PGSlot40`–`PGSlot79`) under a second stand-in
  star on the far side of Kerbol. Same archetype counts per group, so mapping does not change: no `KspMapper.Version`,
  `GeneratorVersion` or golden change. `PoolLayout.Version` 3; v1 and v2 saves load as a prefix with group 1 empty.
- **Roles, not slots, swap:** "here" is the group of the system the active vessel is in, "there" is the other one.
- **Cost:**
  - 40 more hidden slots: about +0.15–0.2 s of startup and +26 MB of managed memory, always (measured for 38 slots in
    P3);
  - a second live system: an estimated 150 MB or so while it is loaded (not measured);
  - about 45 code sites must learn the group, and 9 of them would damage the system the player is in if left as they
    are (§3).
- **Gain:**
  - a second system can be loaded and handed off to KSP's map from anywhere, including from inside a generated system;
  - trips between loaded systems are about 1 s insert trips, and re-skin trips lose their hop;
  - vessels of both systems are live in the Tracking Station.

## Words
- **Group 0, group 1:** fixed blocks of slots. Group 0 is `PGSlot00`–`39` (body indices 17–56, today's pool); group 1
  is `PGSlot40`–`79` (indices 57–96). A slot never changes group.
- **Here (A) and there (B):** roles, computed, never stored. Here is the group whose system holds the active vessel;
  there is the other group. At home (Kerbol) both groups are "there".
- **Loaded system:** a system shown by either group. "The loaded system" (singular, `GalaxyScenario.CurrentSystem`)
  goes away.
- **Preload:** loading a system into the there group before a trip, so the trip is an insert trip.

## 1. Goal and the role rule

**Goal.** Two generated systems are real KSP bodies at the same time: one where the player is, and one being browsed
or travelled to. On arrival the roles swap.

**Not in scope:**
- a third system (another 40 slots, another ~150 MB);
- moving a loaded system from one group to the other (never needed, DP4);
- background re-skins without a freeze (step 7, built after the rest; see §7);
- any change to generation, mapping or slot archetypes;
- career rules for foreign systems (P4 step 7), beyond what doubling changes (R5).

**The role rule.**
- One function, `PoolGroups.Here()`, gives the star of "where you are":
  - in flight, the active vessel's star (`ActiveStar.ForVessel`, `Stars/ActiveStar.cs:54`);
  - in map view and the Tracking Station, the map target's star;
  - at the Space Center, home.
  The sky already chooses its view this way (`Rendering/SkyRenderer.cs:439-446`).
- The here group is never re-skinned. `BodyReskinner.CheckQuiet` already refuses a slot with a vessel in its subtree or
  the active vessel in its SOI (`Pool/BodyReskinner.cs:398-434`).
- Roles swap whenever the active vessel's star changes: an insert trip into the other group, or a vessel switch (map
  view "Switch to", the Tracking Station's "Fly"). Nothing is stored, so nothing has to be swapped.
- **Which group a new system goes into** (DP6):
  1. in flight with the vessel in a generated system: the there group;
  2. otherwise (home, Tracking Station): an empty group, else the group loaded longer ago.
  The confirm names the system that leaves KSP and the vessels that will be parked.

**What the player sees.**
- **Tracking Station:** Kerbol's system and up to two generated systems, each under its own star, with every vessel in
  them listed and flyable. Zoomed out, the view still frames one system: the map limit comes from the systems' own
  orbits (`BodyReskinner.cs:1188-1222`), and the two systems are 2e13 m apart. To get to the other one, focus a body or
  vessel there, or go through the galaxy map. Light comes from the focused system's star (§4).
- **Galaxy map:** both loaded systems are drawn from KSP's own orbits and hand off to KSP's map (today only one,
  `GalaxyMap/GalaxyMapMode.cs:633`). "Load into KSP" works in flight from inside a generated system (today refused,
  `Swap/SystemLoader.cs:37-41`).
- **Flight:** map view can focus any body of either system; precision at 2e13 m is UNVERIFIED (R1). Trips between home
  and the loaded systems, and between the two loaded systems, are insert trips. A trip to a third system loads it into
  the there group first.

## 2. Layout and save

### Slots
| Slots | Index | Group | Role | Parent at spawn |
|---|---|---|---|---|
| 00 | 17 | 0 | ProxyStar | Kerbol, mean anomaly 0 |
| 01–39 | 18–56 | 0 | as v2 | `PGSlot00` |
| 40 | 57 | 1 | ProxyStar | Kerbol, mean anomaly π |
| 41, 43–49 | 58, 60–66 | 1 | Planet | `PGSlot40` |
| 42 | 59 | 1 | CompanionStar | `PGSlot40` |
| 50–51 | 67–68 | 1 | OceanPlanet | `PGSlot40` |
| 52–59 | 69–76 | 1 | GiantPlanet | `PGSlot40` |
| 60–79 | 77–96 | 1 | Moon | `PGSlot40` |

- Group 1 repeats the v2 table (`Pool/PoolLayout.cs:98-107`) offset by 40. Inside each group, planets come before moons,
  as stock's index-order body update needs (how-it-works §5).
- `SlotDefinition` gains `Group` and `GroupSlot` (0–39). `ParentSlot` becomes the group's ProxyStar; today it is 0 for
  every slot (`PoolLayout.cs:137`, used at `Pool/PoolInjector.cs:158` and `:562`). Placeholder orbits use `GroupSlot`
  (`PoolInjector.cs:289`).
- **Limits per group (a trap).** `PoolLayout.Limits` counts every slot of a role (`PoolLayout.cs:116-117`) and feeds the
  mapper that loads systems (`Swap/TestSystems.cs:44-45`, `:104`). With 80 slots as they are counted now, that would be
  `PoolLimits(16, 16, 4, 40, 2)`. Every system would then map differently (more moons kept, planets placed
  differently). Parked systems are mapped again on load (how-it-works §12), so bodies would move under parked vessels.
  Counting one group gives `PoolLimits.Default` (`ProceduralGalaxies.Core/Ksp/ScaleProfile.cs:60-81`) and leaves
  mapping unchanged. Likewise `SkinApplier.Build` takes the first free slot of a role anywhere in the layout
  (`Swap/SkinApplier.cs:40-45`) and must stay inside its group.
- Names keep two digits. `BodyReskinner.LevelShiftFor` parses exactly two (`BodyReskinner.cs:817-826`), so 100 slots is
  the naming limit.

### The second stand-in star
- **Orbit:** `PGSlot00`'s orbit (`PoolInjector.cs:289-294`: inclination 0, e 0, SMA `ProxyDistanceM`), with mean
  anomaly at epoch π. Equal periods (about 1.8e11 s, some 20,000 Kerbin years) keep the two stars opposite forever.
  The star's spec has no orbit, so re-skins never move it (research 25 §1.2; `BodyReskinner.cs:528-531`).
- **Distances:** each star is 1e13 m from Kerbol (the M2 choice, `docs/m2-results.md`) and 2e13 m from the other.
  Flying in group 1 is the same precision regime as group 0 today. M2 also flew vessels around a ProxyStar 1e14 m out
  with no exceptions. The 2e13 m separation matters only when one system is drawn from the other (R1).
- **SOI:** the same explicit `min(4e12, 0.4 D)` (`PoolLayout.cs:77`). The stars are 2D apart, so the two SOIs (0.8D
  together) never touch, at any test distance.
- **Orbit lines:** `ProxyOrbitLine` and the reskinner already hide the line of every ProxyStar-role slot
  (`Pool/ProxyOrbitLine.cs:19-31`, `BodyReskinner.cs:383-392`, `:1131-1136`). Nothing to add.
- **Fallback:** 90° instead of 180° (1.41e13 m apart) if R1 shows jitter at 2e13 m.

### Version 3 and older saves
- `PoolLayout.Version` becomes 3. `IsPrefix` (`PoolLayout.cs:123`) becomes "1 ≤ saved ≤ 3": v2's slots are v3's first
  40 with the same roles, order and indices, and v1's two slots come first in both.
- A v1 or v2 save takes the existing prefix path (`GalaxyScenario.cs:251-254`). Its system becomes group 0's,
  `Reconcile` confirms its vessels, group 1 is empty, and it is written back as v3. No vessel moves.
- **Downgrade** (a v3 save in a v2 build): path (c) keeps the pool state but does not apply it
  (`GalaxyScenario.cs:232-238`), and the v2 save drops the unknown `GROUP` node. Group 1's vessels point at indices
  57–96, which do not exist, so stock drops them (how-it-works §12). Not supported, as with any newer layout; the
  release notes must say so.

### The save node
```
SCENARIO { name = GalaxyScenario
  seed  densityPerMille  generatorVersion  poolVersion = 3
  EDIT { ... }
  currentSystem                             group 0, where v2 writes it
  loadOrder                                 new: group 0's load sequence number (for "loaded longer ago")
  SLOTMAP { SLOT { index name vbid } }      group 0: slots 0-39
  MATERIALIZED { ... }                      group 0
  GROUP { index = 1                         new: group 1, the same keys
    currentSystem  loadOrder
    SLOTMAP { SLOT { index = 40..79  name  vbid } }
    MATERIALIZED { ... BODY { slot = 40..79 ... } }
  }
  PARKED { ... }  TRAVELLER { ... }  SWAP { ... }  revertBlocked  destination     unchanged
}
```
- Group 0 stays where v2 writes it. A v2 save is then already a valid v3 save, and the scripts and dev routes that read
  `currentSystem` keep working. A symmetric `GROUP { index = 0 }` is tidier but needs a migration for no gain.
- `PARKED` is keyed by system, not slot (`Persistence/ParkedVesselStore.cs:8`): unchanged. A system parked out of
  group 0 can come back in group 1, because stamps resolve by VBID first (`Persistence/VbidStamping.cs:259-260`) and
  `Restore` writes the new REF and `PG_SLOT` (`Persistence/VesselParking.cs:186-196`).
- **Invariant (DP4):** a system is shown by at most one group. `SkinApplier.Apply` refuses a system the other group
  shows, so `PoolRegistry.FindShowing` (`Pool/PoolRegistry.cs:63-68`) stays unambiguous.
- `TRAVELLER` stays a log. Core `Traveller` format 3 adds the other group's system at departure;
  `loadedAtDeparture` (`ProceduralGalaxies.Core/Travel/Traveller.cs:39-57`) keeps meaning the system the trip used.

### Test overrides
- **`PG_PROXY_DISTANCE`** sets D for both stars. The SOI rule and the opposite placement keep the two SOIs apart for
  every allowed D (1e11–1e15 m, `PoolLayout.cs:79-92`).
- **`PG_POOL_SLOTS=N`** keeps the first N slots of the whole list today (`PoolLayout.cs:138-148`), which would cut group
  1 in half. Proposed: N slots per group (group 1 then starts at slot N, so its names differ).
- **`PG_POOL_GROUPS=1`** (new) injects group 0 only, to measure what group 1 costs (§6).
- All three stay test-only. A v3 save with vessels in group 1 loses them under either pool override.

## 3. Code that assumes one loaded system

Sites marked **(!)** would act on the here group if left as they are. Everything else would fail or show wrong data.

**Pool and save**
- `Pool/PoolLayout.cs:98-150`: the v2 table, `ParentSlot` 0, `Limits`, `IsPrefix`, `PG_POOL_SLOTS` (§2).
- `Pool/PoolInjector.cs:158`, `:289-294`, `:562`: parent and placeholder orbit per group; π for `PGSlot40`.
- `Pool/PoolRegistry.cs:27-71`: add `GroupOf(slot | body)`, `SlotsOf(group)` and `ProxyOf(group)`. Global
  `FindShowing` is fine under DP4.
- `GalaxyScenario.cs:48-55`, `:88-98`, `:178-255`, `:277-305`: one `slotMap`, `Materialized` and `CurrentSystem`, and
  `SetMaterialized` clears the whole slot map (`:95`). Make these per group. `CurrentSystem` gives way to
  `SystemIn(group)`, `IsLoaded(star)` and `GroupShowing(star)`.
- `Swap/SkinApplier.cs`:
  - `:26-61` `Build` takes any free slot;
  - `:134-139` **(!)** the apply parks every unassigned slot, which would hide the whole other group;
  - `:146`, `:154-162` **(!)** a failed apply hides every slot;
  - `:185-234` `EnsureApplied` handles one system.
  All per group.
- `Persistence/VesselParking.cs`:
  - `:86` pins the surface version from `CurrentSystem`;
  - `:92-109` **(!)** `ParkPoolVessels` (Tracking Station) parks vessels of every slot;
  - `:115-125`, `:159-168` `InPoolSystem` and `PoolSystemVessels` mean "any pool body".
  Add `InGroup(v, g)` and `GroupVessels(g, except)`.
- `Persistence/VbidStamping.cs:324-330`: `Reconcile` reads `scenario.SlotVbid(slot)`; read the slot's group map. Stamp
  and resolve are slot- and VBID-based already.
- `Persistence/SurfacePins.cs:29-35`: `CurrentSystem` becomes `GroupShowing(star)`.
- `Pool/BodyReskinner.cs:528-551`: `ResolveParent` falls back to the layout parent, which becomes the group's ProxyStar.
  Park's child loop (`:336-338`), `ApplySoi` (`:600-615`) and `RecomputeMapLimits` (`:1188-1222`, it already handles
  several pool stars) need nothing.

**Loading in flight and the Tracking Station**
- `Swap/InFlightReskin.cs`:
  - `:23-37` `WhyNot` refuses when the vessel is in any pool system; refuse only for the target group;
  - `:46-59` **(!)** `Pack` puts every loaded vessel on rails for the unpack hold, including a plane flying in A's air
    during a load into B; needs a gate (§5) or the split apply;
  - `:70-100` **(!)** `ClearPoolTargets` clears any pool target or map focus, including a docking target in A; clear
    only targets in the target group;
  - `:133-145` **(!)** `ResetTerrain` runs `ResetAndWait` on every shown sphere, including the one under a vessel
    landed in A (what that does is UNVERIFIED); reset the target group only;
  - `:170-189` `ProxyStar` and `ProxyStarShows` return the first ProxyStar slot; use `ProxyOf(group)`.
- `Swap/SystemLoader.cs`:
  - `:34` "already loaded" checks `CurrentSystem`; use `IsLoaded`;
  - `:37-43` refuses with the vessel in L;
  - `:50-68` `VesselsToPark` counts every pool vessel in the Tracking Station branch;
  - `:82-102`, `:111-153` both load paths, per group;
  - `:155-161` `NameOf` reads the one `Materialized`.
- `Physics/FrameSafety.cs:49-77` **(!)** clears `inverseRotation` on every pool body and warns when the dominant body is
  one. Limit both to the target group.
- `Swap/SwapTransaction.cs:125-131`, `:188`, `:262-265` and `Swap/SwapDebugWindow.cs:72-157`: the M1 debug swap. Keep it
  on group 0 and say so.

**Travel**
- Core `Travel/TripKind.cs:119-138`: `Classify(origin, destination, loadedSystem)` takes one loaded system. It needs both,
  plus the group a re-skin would replace (§5). `ParkedSystem` and `LoadedAfter` (`:103-109`) follow, and
  `tests/.../Travel/TripKindTests.cs` with them.
- `Swap/TripCheck.cs`:
  - `:94-100` the origin is `CurrentSystem` when the star is a pool body; use the star's group's system;
  - `:126-136` `ToPark` is every pool vessel; use the replaced group's;
  - `:187-213` `DestinationStar` treats "loaded" as `CurrentSystem`;
  - `:217-222` `LoadedTripStar` and `:322-327` `NameOf`: per group.
- `Swap/TravelTransaction.cs`:
  - `:148-171` `Prepared` skips `CurrentSystem`; use `IsLoaded`;
  - `:74`, `:272`, `:351-360` the hop: dropped, since the re-skinned group never holds the traveller;
  - `:362-389` park, apply and restore act on the there group;
  - `:443-447` `InsertByReload` re-plans from `LoadedTripStar`; use the destination's group;
  - `:517-525` `RefIndexFor` takes "the" ProxyStar; use the proxy of the group showing the destination.

**Stars, sky, looks**
- `Stars/ActiveStar.cs:87-97`: `SpecOf` reads the one `Materialized`; read the star's group. `StarLight` and
  `MapStarLight` read through it (§4).
- `Rendering/SkyRenderer.cs:71`, `:103-115`, `:117-138`, `:162-171`: two views (home, foreign), chosen by "is the star a
  pool body". Use three (§4).
- `Pool/ScaledLooks.cs:126-145` (graphics setting change) and `:587-593` (`SpecOf`): per group.
- `Compat/ScattererAtmo.cs:35`, `:100`: every slot's Scatterer sun is `PGSlot00`; use the slot's group star.
  `:235-241` `SunColor` comes from the one `Materialized`.
- `Compat/EveClouds.cs:148-195`, `:335-349` **(!)**: works per slot, but every emit runs EVE's `Setup()`, which rebuilds
  every layer, including the clouds the player is under in A (R3).

**"Where you are" (P4 problem 1)**
- These sites treat "the loaded system" as where the player is:
  - `Navigation.cs:53`;
  - `UI/GalaxyContext.cs:90`, `:178-179`; `UI/DetailPane.cs:167`;
  - `UI/Panels/TravelPanel.cs:34-36`; `UI/Panels/SystemPanel.cs:71`, `:81`; `UI/Panels/GalaxyPanel.cs:147`, `:433`;
  - `GalaxyMap/GalaxyMapMode.cs:569-574`, `:1662-1675`, `:1681`; `GalaxyMap/GalaxyMapHud.cs:286-292`.
- With two loaded systems there is no single one, so all of these use `PoolGroups.Here()`. This is P4's D3 fix,
  planned for P4 step 5; the double pool needs it first.

**Galaxy map**
- `GalaxyMapMode.cs:633`, `:898`, `:910-913`, `:1028`, `:1042`, `:1066`: "is it loaded" means `CurrentSystem`; use
  `IsLoaded`. `ShowCurrentSystem` (`:716-737`) already finds the slot showing the star, so hand-offs then work for both
  systems.
- `:1227-1237` `StockMapSystem` returns `CurrentSystem` for any pool body; return that body's group's system.
- `:1434-1441` `PoolSpec`: per group.
- `:1104-1117` `LoadConfirmText` says the "loaded system's" vessels will be parked; name the replaced group's system.

**Already generic, no change**
- `Physics/FarColliderGuard.cs:217-236` (every body), `ProxyOrbitLine`, `RecomputeMapLimits`, `HomeSystemGuards`
  (`IsPoolBody`), `StockFixes/StoredQuadResync.cs`, `StockFixes/FarVesselPressure.cs`, `ActiveStar_SolarDayLength`,
  `AwayCrew`, `ParkedVesselStore`.

**Dev probes**
- These take one system, or slot 0 or 1:
  - `Dev/AgentBridgeHost.cs:33` (`/park` parks every pool vessel), `:83`, `:280`, `:297` (`/status`), `:595-596`
    (`/restore`), `:622-640`;
  - `Dev/TravelRoutes.cs:71`;
  - `Dev/MapProbe.cs:87`, `:99`, `:220-247`;
  - `Dev/TemplateProbe.cs:479-541`;
  - `Dev/P5Probe.cs:385`, `:607`;
  - `Dev/TravelProbe.cs:164`, `:192-193`, `:926-939`, `:1052-1053`, `:1918-1987`, `:2091-2203`, `:2833-2834` (its
    `Proxy` is slot 0).
- Each gains an optional `group`: by default, the group showing the named star, else 0. `/status` lists both systems
  and each slot's group.

## 4. Light and stars

**Today.**
- **One Sun and one flare per scene.** `Sun.Instance` holds the light, the scaled light and `AU`; `SunFlare.Instance`
  is the flare. Stock points them at Kerbol once. We re-point them:
  - in flight, to the active vessel's star (`ActiveStar.ApplyScene`, `Stars/ActiveStar.cs:131-155`), again on vessel
    change, SOI change, flight ready, and whenever the star changes (`:158-207`);
  - in the Tracking Station and map view, to the star of the map target (`Stars/MapStarLight.cs:22-61`);
  - back to the vessel's star when map view closes (`:29`).
- **Per vessel:** `FlightIntegrator.sunBody` is set before each vessel's thermal pass (`ActiveStar.cs:209-227`), and
  solar panels and radiators track their own vessel's star (`:120-128`, `:249-270`).
- **Per scene:** `PhysicsGlobals.solarLuminosity` is the active vessel's star (`:106-118`). Loaded vessels are always
  within physics range of the active one, so they share its star.
- **Per body:**
  - local time and the dawn glow swap `Planetarium.fetch.Sun` to the body's own star for the pure calculation
    (`Stars/StarLight.cs:158-206`);
  - the solar day is measured against the body's own star (`ActiveStar.cs:281-294`).
- Light intensity follows the flux at the viewer (`StarLight.cs:65-106`).
- Every "which star" decision goes through `ActiveStar.StarOf`, the first star up the parent chain (`:36-47`). It
  already returns the right ProxyStar for a body in either group.

**What changes.**
- **The spec lookup.** `SpecOf` (`ActiveStar.cs:87-97`) must find the star's spec in its own group. `StarLight.Apply`,
  `ApplyFlare` and `MapStarLight`'s flare key (`MapStarLight.cs:45`) then work for both stars. The comment at `:43-44`
  ("every generated system's star is the same slot body") stops being true. The key is the spec, which still changes
  when the star does, so the code stays right.
- **Scatterer:** each group's planets name their own star (§3).
- **One light:** only the system the camera looks at is lit right. In map view the target rule picks B's star as soon
  as B is focused. Seen from A in flight, B is 2e13 m away and smaller than a pixel. Today's home-from-L view works the
  same way.
- **One flare:** no flare for the other foreign star, as Kerbol has none seen from L today.

**The sky.**
- **Today:** two skies (home and foreign), picked by "is the view star a pool body" (`SkyRenderer.cs:117-138`). They
  are built one at a time on a worker, 3.1 s mean, and each holds 16.8 MB of far cubemap plus about 0.5 MB
  (`docs/p5-results.md:128-129`).
- **Proposed (DP10):** three views (home, group 0, group 1), picked by the view star's group.
  - The view of the there group is built only when the camera needs it (a focus there in the Tracking Station or map
    view). A preload then starts no 3 s bake, and the third 17 MB is held only after use.
  - Until a view is ready, the stock background shows (`:133`).
  - A re-skinned group's view is dropped as today: `Want` drops a view whose system changed (`:145-156`).

## 5. Travel

### Trip kinds
| From \ To | Home | X, loaded in the other group | G, not loaded |
|---|---|---|---|
| Home | refused | insert | load G into a group (empty, else loaded longer ago; its vessels parked), insert |
| Y, the here group's system | insert at Kerbol | insert | load G into the there group (X's vessels parked), insert; no hop |

The same system is refused. An origin in a generated system that is not loaded cannot occur in flight.
- **Insert trips** use today's in-scene path (`Swap/TravelTransaction.cs:392-438`: skip, `SetShipOrbit` onto the
  arrival around the destination's star, `AfterSwap`, `updateFromParameters`), with REF = the proxy of the destination's
  group (`RefIndexFor`, `:517-525`).
  - Measured: 1.0–1.2 s, mostly two saves of about 0.5 s each; the trip itself takes 15 ms (`docs/p4-plan.md` step 2
    results).
  - New: an insert from one generated star to the other (Y → X) moves the vessel 2e13 m. P0.11 tested Kerbol ↔
    `PGSlot00` (1e13 m). Y → X is UNVERIFIED (test `trips`).
- **Re-skin trips** lose the hop (`:272`, `:351-360`), since the group being re-skinned never holds the traveller. Y
  stays loaded with its vessels; the there group's system is the one that leaves KSP. Today an L → G trip parks L.

### Preloading
- **What it is:** the galaxy map's load in flight (`SystemLoader.LoadInFlight`, `Swap/SystemLoader.cs:111-153`), aimed
  at the there group and allowed with the vessel in a generated system.
  - Measured with the vessel at home: G loaded in 1.7 s and L back in 0.5 s (p4-plan step 2).
  - The main-thread apply over 100 systems: 143 ms median, 525 ms p99 (`docs/p3-results.md`, "Re-skin time").
- **When (DP8):**
  - explicitly: "Load into KSP" on the galaxy map, or in the Travel tab;
  - when "Review trip" opens for a destination that is not loaded;
  - never on its own when a destination is set: it can park vessels and freezes the game for up to about 0.5 s.
- **A trip to a destination that is not loaded** runs the preload inside the transaction, after the backup: backup →
  pack → park the there group's vessels → apply → `ResetAndWait` on that group → restore → CommNet reset → skip →
  insert → commit.
  - That is today's re-skin trip without the hop and without the flight reload.
  - The owner chose a reload for trips that re-skin (p4-plan, "Owner answers on research 25"). But arriving in scene at
    a system re-skinned earlier in the same flight already happens today: a map load at home, then a home → L insert
    trip. Keeping the reload is question Q5.
- **Gate:** the vessel's own group is untouched, but `Pack` puts every loaded vessel on rails for the unpack hold
  (`InFlightReskin.cs:46-59`). Until the split apply exists, a preload in flight needs the trip gate's rows: not in an
  atmosphere, warp 1×, and a state where stock would save.
- **Split apply (step 7; built, see §7 "Step 7 as built"):**
  - Park the there group's vessels in one frame, then apply one slot per frame with saving locked until the last slot.
    `Dev/TravelProbe.cs:2098-2203` already does this for P0.9.
  - Research 25 §3.1: this is safe once every vessel of the group is parked and quicksave is locked.
  - The preload then becomes a background job, with no pack and no long frame.
  - As built, every load into the other group (the map, the Tracking Station list's Fly) is a split load; the gate above
    belongs to the one-frame path only, which stays as the fallback.

### Failure, revert and backups
- **Insert trips:** unchanged. The backup `pg-before-trip` is written before anything and the commit `persistent`
  after; any failure in between reloads the backup (research 25 §3.5). Revert is blocked after the trip.
- **Preload:** as the map load in flight today. No save is written, and revert is blocked afterwards
  (`SystemLoader.cs:146-148`, cheat sheet #34). A failed apply now hides only the there group (§3), and its vessels
  stay parked. The here group and the player's vessel are untouched, so a failure stays contained.
- **F9 and revert across group changes:** `EnsureApplied` re-applies each group from the save. M1 verified F9 across a
  pool change for a single group.
- Revert after a preload could later be allowed, since the vessel's own group did not change (question Q6).

### Core and the Travel tab
- **Core:** `TripRoute.Classify(origin, destination, here, there, replaced)`, with tests (as built: the systems per group
  and the replaced group's index, §7 "Step 5 as built"). The kinds become Insert and ReskinInsert (park the replaced
  group's vessels). Planner, aiming, clearance and `ArrivalOrbit` do not change: the
  arrival reference stays "ProxyStar", and the plugin maps it to a group.
- **Travel tab (P4 step 5):** the confirm window says "Load G into KSP: X leaves KSP, and its N vessels are parked until
  you load it again."

## 6. Memory and performance

### What is measured
- **Hidden slots** (P3, 2 against 40 slots on Almost-Stock; `docs/p3-plan.md:329-337`):
  - injection 9 → 31 ms, fix-up 6 → 19 ms, ready after spawn 516 → 611 ms (+95 ms);
  - main menu after GC: +26 MB managed, +1 MB Unity native.
- **Today's log** (2026-12-05 22:24, 57 bodies):
  - injection 58.0 ms;
  - `OnPSystemReady` fix-up 73.0 ms, of which parking is 39.9 ms;
  - `OnPSystemReady` comes 917 ms after PSystemSpawn's `Awake`.
- **A loaded system, by parts.** No whole-system figure exists.
  - Scaled textures: 5.3 MiB per solid body of radius ≥ 450 km (2048 wide, colour plus normal, DXT5 with mips) and
    1.3 MiB below that (1024) (`ProceduralGalaxies.Core/Surface/SurfaceTextures.cs:45`, P3 budgets). Giants:
    2048×1024 DXT1 bands (`ProceduralGalaxies.Core/Surface/GiantLook.cs:42`). Cloud and lava-glow maps (R8) on bodies
    with air or lava (`Pool/ScaledLooks.cs:231-242`).
  - Generated scaled mesh: about 2 MB per solid slot with its CPU copy (research 17, "Memory" table;
    `BodyReskinner.cs:882`).
  - Biome map: 512×256×3 bytes per solid body (`Pool/PGBiomeMap.cs:23`, `:49`).
  - Sky view: 16.8 MB far cubemap plus about 0.5 MB.
  - Vessels live instead of parked: P0.9's leak was 6.2 MB of Mono per trip for 8 vessels, about 0.8 MB each (a rough
    proxy).
- **Totals for context:** Unity native 2.19–2.21 GB and Mono 1.03–1.06 GB over 100 systems with no trend (P3); Mono
  1.26–1.43 GB with the sky (P5).
- **PQS:** far spheres, rocks, pebbles and scatter are built near the camera only, so the there group adds next to
  nothing there. UNVERIFIED for a far sphere after `ResetAndWait`.
- **Close-up map:** one body at a time across all slots (11 MB, `ScaledLooks.cs:513-575`): unchanged.

### Measured in step 0 (2026-12-06, `tools/ingame/dpoolmem.py`, save `pgdouble`, Almost-Stock, RTX 4080)
Each system loaded in the Tracking Station against an empty one (star 5 of sector 420.0.0, a brown dwarf with no bodies),
two rounds, after a forced GC. Sizes are the census of sector 420.0.0 (1 566 stars: bodies p50 3, p90 10, p99 19,
max 29; `scan` over `KspMapper` with `PoolLimits.Default`).

| System | Load (TS) | Unity allocated | Mono used | Left after the empty one again |
|---|---|---|---|---|
| S794, median, 3 bodies | 0.22–0.25 s | +7.0–7.1 MB | +1–16 MB (noisy) | 0 |
| S1062, p90, 10 bodies | 0.26–0.30 s | +8.0–8.7 MB | +4–7 MB | under 1 MB |
| S1190, p99, 19 bodies | 0.64–0.70 s | +18.4–19.8 MB | −8 to +6 MB | under 1.5 MB |
| S717, largest, 29 bodies | 1.13 s | +35.6–38.6 MB | +10–14 MB | under 3 MB |

- GPU memory (`nvidia-smi`, empty against loaded, p99 and largest, two rounds): changes within ±18 MiB, the driver's own
  noise. The generated textures are not visible as a step; the driver pools memory, so a real cost of a few tens of
  MiB cannot be ruled out.
- Private bytes are not reported under Proton (0).
- **Result:** a second live system costs about 7–40 MB of RAM by size, far under the estimate below and the 250 MB
  budget. The estimate is kept for its reasoning.

### Measured: group 1's hidden slots at startup (2026-12-06, `tools/ingame/dpoolstart.py`, three launches each)

| | Full pool (80) | Group 0 only (`PG_POOL_GROUPS=1`) | Group 1 costs |
|---|---|---|---|
| Injection | 169 ms | 74 ms | +95 ms |
| `OnPSystemReady` after PSystemSpawn's Awake | 1 479 ms | 1 028 ms | +450 ms (stock spawning the bodies) |
| Our fix-up | 74 ms | 57 ms | +17 ms |
| Log start to main menu | 94.6 s | 93.3 s | +1.3 s (spread ±1.5 s) |
| Unity allocated at the main menu, after GC | 2 161 MB | 2 156 MB | +5 MB |

Mono after GC at the main menu ranged 713–1 009 MB between launches, too wide to see the slots (means 884 and 789 MB).
About +0.55 s of startup: over the proposed 0.3 s budget, about 0.5 % of a 94 s load. Accepted as is (no owner
objection to the cost so far); the injection itself cannot be made optional without changing body indices.

### Estimate (UNVERIFIED, before step 0)
- **40 more hidden slots, always, even if group 1 is never used:** +0.15–0.2 s of startup and +26 MB managed. Our
  131 ms scales with the slot count, and stock's spawn of the extra bodies comes on top: in P3, about 45 of the 95 ms
  were stock's.
- **A second live system,** for a p99 31-slot system (about 22 solid bodies, 8 giants, a few with clouds):
  - textures about 70–90 MiB, meshes about 45 MB, biome maps about 9 MB: about 130–150 MB native;
  - 17 MB more once its sky is built;
  - about 1 MB of Mono per vessel there;
  - the textures also take GPU memory.
- **Per frame:** about 40 more bodies in `Planetarium.Orbits`, updated every tick; the there group's unloaded vessels
  on rails; CommNet nodes for them; and the 4 Hz `FarColliderGuard` and per-frame `ProxyOrbitLine` checks over 97
  bodies. Each is small.
- **GC:** Mono's collector marks the whole heap. P3 saw 20–60 ms stalls over an ~880 MB heap (`docs/p3-results.md:57`).
  More live vessels and specs lengthen every collection.
- **Loading another save:** `EnsureApplied` re-skins both groups (2 × 143 ms median, 2 × 525 ms at p99).

### Measurement plan
1. **Cost of one live system, with today's code.** In the Tracking Station, on a copy of `pgtravel` with nothing loaded
   (or with a small dev route around `SkinApplier.ParkAll`):
   - `POST /gc`, then read `/status` memory (`Dev/AgentBridgeHost.cs:538-553`: Mono, Unity allocated and reserved,
     private bytes);
   - `POST /materialize {star}` (`:603-618`), wait 3 s for textures, `POST /gc`, read again; once more after the sky
     view is built;
   - five systems: small, median and p99 from `GoldenCheck --census`.
2. **Hidden slots:** with layout v3, `PG_POOL_GROUPS=1` against the default: the three log lines above and main-menu
   memory after GC, five launches each.
3. **Frame time:** flight in group 0, with group 1 empty and with it loaded. p50 and p95 frame time and FixedUpdate over
   60 s, in orbit and landed (the P5 sky method).
4. **GC pause:** forced GC duration and the longest frame over 5 minutes, group 1 empty against loaded.
5. **Soak:**
   - 20 preloads into group 1 while flying in group 0 (the P0.9 method: Mono after GC, slope of the second 10 at most
     0.5 MB each);
   - four rounds of Y → X → home → Y, which must stay flat, as the 1264, 1321, 1237 and 1263 MB of P4 step 2 did.

Proposed budgets: at most 0.3 s of startup and 40 MB idle; at most 250 MB with group 1 loaded; frame time within 2 %.

## 7. Risks, tests and steps

### Risks and behaviour to verify in game
- **R1 Drawing one system from the other.** In P4 step 0, map view showed satellites and CommNet links jumping 1e13 m
  from the floating origin, after a crash in G. Group 1 seen from group 0 is twice as far, so float steps are twice as
  big. The Tracking Station is not affected: both systems sit 1e13 m from Kerbol, as L does today. Fallback: put the
  second star at 90°.
- **R2 Flying in A while loading B.** The pack and the unpack hold apply to every loaded vessel (§5). Gate it, or build
  the split apply. Both done: the gate (step 4) for the one-frame path, the split load (step 7), which packs nothing.
- **R3 EVE.** Emitting B's clouds runs `Setup()`, which rebuilds A's layers in view (`EveClouds.cs:335-349`). Check on
  the Looks-EVE install.
- **R4 Scatterer.** Each planet's sun needs its group's star. Scatterer reading a new `Atmo` node later in the same
  scene is already marked M1-VERIFY (`ScattererAtmo.cs:22-27`).
- **R5 Career keys.** Science subjects, progress nodes and crew logs key on `bodyName`. A system shown in group 0 now
  and in group 1 later collects under two slot names (`PGSlot05`, `PGSlot45`): science twice, firsts twice. Today a
  slot already serves many bodies (how-it-works §12). Options: accept it; load a system back into the group it last
  used when free ("sticky group"); or P4's O11 (subjects keyed by VBID).
- **R6 97 bodies in stock code.**
  - `ExplorationContract` compares reached bodies against `Bodies.Count / 2` (`Stars/HomeSystemGuards.cs:38`): 48
    instead of 28.
  - `ProgressUtilities.GetProgressLevel` counts reached slots.
  - Lists by body index, such as the Delta-V app's dropdown (`HomeSystemGuards.cs:36`), get 40 more `PGSlotNN` entries.
    Whether hidden slots show there is UNVERIFIED.
- **R7 Mods that walk the body list** see 80 slots: Kerbalism (per-body radiation), SCANsat (per-body maps), MechJeb and
  KER body pickers, Contract Configurator (its body choice bypasses our guards on stock methods), DOE (per-body
  flares), Trajectories, RealAntennas (a CommNet subclass; its reset path, research 09 §3.11). All UNVERIFIED; none are
  on the test installs.
- **R8 CommNet.**
  - Hidden slots keep an occluder; where it sits is UNVERIFIED (research 25 §1.5).
  - The reset after a preload rebuilds the whole network, A's links included; the cost and any flicker are UNVERIFIED.
  - P4's O15 (a relay at each foreign star) would need one relay per group.
- **R9 Downgrade** loses group 1's vessels (§2).
- **R10 Landed vessels of the other group** sit 2e13 m from the floating origin. `FarVesselPressure` covers only
  vessels off the ground. Landers at 1e13 m are already today's case (L's landers while the player is at home). Test
  that landers in B stay LANDED through a long stay in A.

### In-game tests
A new script, `tools/ingame/dpool.py`, on save `pgdouble` (a copy of `pgtravel`).
- **`layout`:**
  - 97 bodies; `PGSlot40` at index 57, a ProxyStar with Kerbol as parent and SMA = D;
  - the two stars opposite (separation 2D ± 1 m);
  - group 1's slots under `PGSlot40` and hidden; both orbit lines off; map limits unchanged with group 1 empty.
- **`migrate`:**
  - `pgtravel` (v2) loads as a prefix: its system in group 0, every pool vessel confirmed, written back as v3;
  - a v3 save with both groups loaded, reloaded: the same skins, every vessel confirmed;
  - switching between two v3 saves with different groups.
- **`load`:**
  - in flight in group 0 (in orbit, and landed), load G into group 1 from the galaxy map;
  - group 0 untouched: vessel count, target kept, spheres not reset, no PQS restart, the lander still;
  - G's vessels restored; CommNet occluders right in both groups; the confirm lists only group 1's vessels;
  - Tracking Station loads pick the empty group, else the one loaded longer ago.
- **`trips`:**
  - Y → X, X → home, home → Y, and Y → G (G not loaded: it replaces X, no hop);
  - same pid and persistentId; REF and `PG_BODY` right; orbit equal to the plan to 1e-9; the clock exact; parked and
    restored counts right;
  - a failure injected at each step reloads the backup; the gate.
- **`light`:** `Sun.sun`, the flare key and luminosity in flight in each group; map focus on a body of the other group;
  the Tracking Station; `FlightIntegrator.sunBody` and solar panel output for a vessel in each group.
- **`map`:** hand-offs into both systems from the Tracking Station and from flight; screenshots for R1 at the closest
  zoom on a small moon and a vessel.
- **`mem`:** the measurement plan (§6).
- **`career`** (a career copy): no contract targets slots 40–79; exploration progress; science subject IDs for a body
  shown in group 0, then in group 1.
- **`mods`:** R3 on Looks-EVE, R4 on Looks-Scatterer.
- **Regression:**
  - `p4step2.py trips fails gate mapload` (148 checks), with group 1 empty and with it loaded;
  - a `p3soak.py` subset;
  - `step7land.py` in group 1.

### Steps
Sizes: S up to about 300 changed lines, M about 300–1,000, L more.

| # | Step | Size | Done when |
|---|---|---|---|
| 0 | Measurement 1 with today's code; owner answers to §8 | S | **done (2026-12-06)**: measured (§6); Q1–Q9 answered |
| 1 | Layout v3: groups in `PoolLayout`, `PoolRegistry` and `PoolInjector`; limits per group; the second star. Nothing uses group 1 yet. **Done 2026-12-06, checked in game:** 80 slots in 2 groups, `PGSlot40` at index 57 opposite `PGSlot00` (2e13 m), group 1 parked and hidden (no map target, not in `Planetarium.Orbits`, lines off), map limit unchanged, no errors in KSP.log; a pgtravel (v2) copy loads as a prefix, 20 pool vessels confirmed, written back as v3 and reloaded the same; `p4step2.py setup trips fails gate mapload` 148/148. Startup: injection 154 ms (58 ms for 40), pool ready 1.43 s after spawn (0.92 s before, one launch each: to measure over several, §6 measurement 2) | M | `layout`, `migrate` (v2 part); `p4step2.py` 148/148 |
| 2 | Group state: scenario and save, `SkinApplier`, `EnsureApplied`, `Reconcile`, `SurfacePins`, `VesselParking`; the lookups of §3 (stars, looks, Scatterer, three sky views); dev routes take `group`. **Done 2026-12-06, checked in game:** `dpool.py migrate load-ts light` 79/79 (see "Step 2 as built" below) | L | `migrate` (v3); a Tracking Station load into group 1 by dev route; `light` (`dpool.py migrate load-ts light`) |
| 3 | Where you are: `PoolGroups.Here`, `IsLoaded`; navigation, panels, map ring and route (P4 D3). **Done 2026-12-06, checked in game** (`dpool.py where`, all pass) (see "Steps 3 and 4 as built") | S–M | the UI measures from the vessel's system (`dpool.py where`) |
| 4 | Loading into the other group: `SystemLoader` in both scenes, `InFlightReskin` per group, the preload gate, hand-offs for both systems; no confirm, a notice after (Q3 as changed); the "loaded in KSP" marker (Q9). **Done 2026-12-06, checked in game:** `dpool.py load` 66/66, `map` all pass (R1 shots of group 1 clean), `p4step2.py` re-run | M | `load`, `map` (`dpool.py load map`); `p4step2.py` 148/148 |
| 4b | Tracking Station remake (owner, 2026-12-06: "show vessels on tracking and load their star system when switched to them ... filtering them by star/planet", then "keep tracking station UI close to stock with IMGUI"): stock's vessel list is replaced by an IMGUI list in KSP's own skin with stock's Tracking Station sprites (a UI style exception, docs/ui/ui-design.md): every vessel, live and parked, as star → planet or moon → vessel, parked ones greyed with "parked" and how long ago; star and body filters as a compact header; stock's vessel-type toggles drive the type filter; stock's info and Fly / Recover / Terminate stay, and Fly on a parked vessel loads its system first (the Q3 rule, no confirm) through a patch on stock's Fly. Click-through lock over the list, KSP's UI scale applied, only visible rows drawn. A vessel count on stars with vessels on the galaxy map. Settings switch back to stock's list. Mockup of the content (in our navigator's look, before the IMGUI decision): https://claude.ai/artifact/2DekhFD2eDHu6YspaysJ3n. **Built 2026-12-06, compile-checked, not yet tested in game** ("Step 4b as built" below): our list in stock's list rect (stock's frame, toggles, tab and buttons stay; its rows hidden by a CanvasGroup), Fly on a parked vessel loads its system then flies it with stock's fly, Terminate removes it from the parked store, a "Systems in KSP" box, vessel counts on the galaxy map, the "Stock vessel list" setting, dev routes `GET/POST /ts-list`; Core model with 34 tests. **Done 2026-12-06, checked in game:** `tslist.py` 15/15 (a load into group 1 parking 3 vessels, parked rows and tags, Fly on a parked vessel in 8 s, the navigator's panel covering the list, the stock list switch); the layout points of "To check in game" seen in screenshots, the rest still open | M | a parked vessel found by star and body filter and flown from the Tracking Station in one click; counts right on the galaxy map |
| 5 | Travel: Core `TripRoute` with tests, `TripCheck`, `TravelTransaction` (insert between groups, re-skin of the there group without a hop, `RefIndexFor`), `Traveller` format 3. **Done 2026-12-06, checked in game:** `dpool.py trips` 270/270 on the first run (see "Step 5 as built"): re-skin trips in scene (Q5), the reload path kept as the fallback | M | `trips` |
| 6 | Measurements, mod and career checks; docs (how-it-works §4, §5, §7, §8; HANDOFF §5). **Run in game 2026-12-06** (see "Step 6 measured in game"): memory 94 MB for the largest system (budget 250), trips flat, career 12/12; frame time over the 2 % budget, traced to stock per-body work and cut by dormant groups (`Pool/DormantGroups.cs`); `mods` (EVE, Scatterer) not yet run | S–M | `mem`, `career`, `mods`; budgets met or accepted by the owner |
| 7 | Split preload in the background. **Built 2026-12-06 and tuned in game the same day** (see "Step 7 as built" and "Step 7 measured and tuned in game"): loads into the other group run as a job a little each frame (a 10 ms budget; each body in three stages; terrain on a worker; vessels parked one a step in flight; one collider rebuild), nothing packed, saving, scene changes, revert, trips and other loads locked until it ends; the one-frame path is the fallback and a dev switch. After the tuning: the job's longest frame of work 13.7-15.1 ms (was 129.7), the longest frame while loading in flight 22.7-23.0 ms (was 141), no Mono collection in a load in most runs (texture scratch pooled, two texture jobs at a time, one piece applied a frame); the Tracking Station's longest frame (150 ms) is stock's reaction to vessel changes there, RECORDed. `dpool.py split load load-warp` all pass but one (fixed and re-run: `split` all pass bar a flaky "under acceleration" refusal leaving flight at its end, now retried), `tslist.py` 15/15, `p4step2.py` see the report | M | a preload with no frame over about 20 ms and no pack (`dpool.py split`) |

**Step 1 as built (2026-12-06).**
- **Table in Core:** `SlotRole`, `SlotDefinition` (now with `Group` and `GroupSlot`) and the slot table moved to
  `ProceduralGalaxies.Core/Ksp/PoolTable.cs`, so the layout rules are unit-tested (`Systems/PoolTableTests.cs`: group 0
  is v2 slot for slot, group 1 mirrors it 40 on with `ParentSlot` 40, limits per group equal `PoolLimits.Default`,
  prefixes 1–3, `PG_POOL_SLOTS` truncation per group). `PoolTable.Version` is 3; `PoolLayout.Version` is the same
  constant. `PoolLayout.Limits` counts group 0 only: no `KspMapper`, `GeneratorVersion` or golden change.
- **Overrides:** `PG_POOL_SLOTS=N` keeps N slots per group (group 1 then starts at `PGSlotNN` with NN = N);
  `PG_POOL_GROUPS=1` injects group 0 only.
- **Second star:** `PGSlot40` gets `PGSlot00`'s orbit with mean anomaly `PoolLayout.SecondProxyPhaseRad` (π; π/2 is
  the one-line fallback), the same explicit SOI, group 1's slots under it with placeholder orbits by `GroupSlot`. At
  `OnPSystemReady` it is checked against `PGSlot00`'s live orbit (put back with a warning if stock's spawn changed it,
  and the separation is logged: "PGSlot40 is … m from PGSlot00 (expected 2E+13 m)"). All 80 slots are parked there
  and checked on every scene load, as before.
- **Group 0 only, everywhere else:** `SkinApplier.Build` takes slots from `SkinApplier.Group` (0); `ApplyAll` refuses
  an assignment outside it; `InFlightReskin.ProxyStar` / `ProxyStarShows` (and so `TravelTransaction.RefIndexFor`) use
  `PoolRegistry.ProxyOf(0)`. Loops that park, hide or check every slot are unchanged (group 1 is parked anyway) and
  carry `Double pool step 2:` comments where they must become per group. The save format is unchanged; v1 and v2
  saves take the prefix path and are written back as poolVersion 3.
- **Small fixes:** `ProxyOrbitLine` logs once per star (one "last logged" renderer would log every frame with two
  stars shown); Scatterer planets-list entries name their own group's star.
- **Dev:** `GET /status` has `pool` (version, `groupCount`, `slotsPerGroup`, distance, phase, `mapMaxDistance`, and per
  group its star, index, shown slots and `starSeparationM`) and, per slot, `group`, `groupSlot`, `meanAnomalyAtEpoch`,
  `inPlanetariumOrbits` and `active`.
- **To check in game** (`layout`, `migrate` v2 part, `p4step2.py`):
  - 97 bodies; `PGSlot40` index 57, ProxyStar, parent Kerbol, SMA = D; `starSeparationM` = 2D ± 1 m; no "put back
    on" warning (M1-VERIFY: stock's spawn keeps the prefab mean anomaly);
  - slots 41–79 under `PGSlot40`, all parked: inactive, not map targets, not in `Planetarium.Orbits`, line off;
    `mapMaxDistance` the same as before with group 1 empty;
  - no new exceptions in `KSP.log` from 97 bodies (stock code that sorts or keys Kerbol's children by SMA now sees two
    equal SMAs; the Sentinel guard covers the one known case);
  - `pgtravel` (v2) loads ("poolVersion 2, a prefix of this build's 3"), its system in group 0, every pool vessel
    confirmed ("Pool vessel check: N confirmed, 0 parked"), written back as `poolVersion = 3`, and reloads the same;
  - startup cost for §6 measurement 2: the three `Pool:` timing lines with and without `PG_POOL_GROUPS=1`.
- **Known from step 1 on (R6):** `FlightGlobals.Bodies.Count` is 97, so `ExplorationContract`'s `Count / 2` threshold
  is 48 instead of 28, and lists by body index (Delta-V app) may show 40 more `PGSlotNN`; the `career` test (step 6).
- **Between steps:** a step 2 save (with a `GROUP` node) opened by a step 1 build loses the node on its next save.

**Step 2 as built (2026-12-06).**
- **Core:** `Ksp/PoolGroups.cs`: `GroupShowing`, `WhyNotShow` (DP4), `NextLoadOrder`, `Choose` (Q3, with Q7's preferred
  group for later), `Duplicates`, and `Check` of one group's saved state; `PoolTable.GroupOfSlot`. 12 tests
  (`Systems/PoolGroupsTests.cs`).
- **Save (DP5):** group 0's keys stay at the top level, plus `loadOrder` (written once it is not 0: a v2 save's group 0
  keeps 0 until a new system loads into it). Group 1 is `GROUP { index = 1  currentSystem  loadOrder  SLOTMAP  MATERIALIZED }`,
  written only while it holds something, so a save with group 1 empty is v2's plus `poolVersion = 3`. On load: slot map
  entries outside their group are dropped; a stored system naming a slot outside its group is kept as read and not applied;
  a `GROUP` node with an index this layout has no group for is kept and written back unchanged, a repeated one is dropped;
  a newer layout's save (case (c)) keeps group 0's keys and every `GROUP` node exactly as read; a system in two groups is
  dropped from the later one (DP4, logged).
- **Scenario API:** `SystemIn`, `MaterializedIn`, `SlotMapOf`, `LoadOrderOf`, `GroupShowing`, `IsLoaded`, `WhyNotShow`,
  `SpecAt`; `SlotVbid` reads the slot's own group's map; `SetMaterialized(group, system)` changes that group only, gives a
  new system the next load order (the same system again keeps it) and throws for DP4. `CurrentSystem` and `Materialized`
  remain, as group 0's, for the callers of steps 3-5.
- **`SkinApplier`:** `Build`, `Apply` and `ParkGroup` take the group. `Apply` refuses (returns false, nothing changed) a
  system the other group shows in the save or on the live slots, parks only its own group's unused slots, and on a
  failure hides only its own group (both (!) sites of §3). Callers ask `WhyNotLoad` (the same check) before they park the
  group's vessels, so a refusal never leaves them parked under a system still shown. `FrameSafety.ClearStaleInverseRotation(group)` clears that
  group only. `ParkAll` is gone.
- **`EnsureApplied`:** re-applies each group that differs from the save. A group whose live system the save puts in the
  other group is hidden first ("Pool: group g shows …, which this save puts in group h; hiding group g first"), so a
  system is never shown twice while saves are switched.
- **Vessel stamps:** `Resolve` takes the saved slot (`PG_SLOT`) first and the slot showing the VBID only without a usable
  one: while a save's vessels load, the live pool still shows the previous save's skins, which can hold the same system
  in the other group. With one group the two always agreed. `Reconcile` checks each slot against its own group's map and
  logs "(confirmed by group: a, b)". For step 4: once loads move systems between groups within a session, a ProtoVessel
  built in scene from an older node (mods that store vessel nodes) would take its old group's slot until the next vessel
  check parks it; prefer the saved slot only while a game loads (marked in `Resolve`).
- **Parking:** `ParkPoolVessels(sc, group)` (-1 = every group), `InGroup`, `GroupVessels`, `ParkPoolVesselsInFlight(…,
  group, …)`; the surface pin comes from the group showing the system. `PARKED` is unchanged, so a system parked out of one
  group comes back in the other (`Restore` writes the new REF and `PG_SLOT`). `BodyReskinner.ResolveParent` looks for the
  parent in the slot's own group only.
- **Group 0's callers:** `SystemLoader` (both scenes), `InFlightReskin` (park, apply, terrain reset, target clearing and
  proxy now take a group), `TravelTransaction`, `TripCheck`'s park list, the debug swap and window and the travel probe all
  pass `SkinApplier.LoadGroup` (0) and leave group 1 alone. Until steps 4 and 5: `SystemLoader` refuses a system group 1
  shows; `TripCheck` refuses trips from or to group 1 ("not available yet"); the debug swap refuses a vessel in group 1.
- **Stars and looks (§4):** `ActiveStar.SpecOf` (and `BodySpecOf`) read the star's own group, so `StarLight`, the flare
  and `MapStarLight`'s flare key work for both stars; `ScaledLooks` reads specs per slot. Scatterer's sun colour comes from
  the planet's own group's star, taken from the apply in progress: it used to read the scenario during the apply and so
  got the previous system's star after a load (a group 0 change, on Scatterer installs only).
- **Sky (DP10):** views `home`, `foreign` (group 0, the label the P5 tests read) and `foreign1`. A group's sky is built
  when the camera needs it, or when no other group's sky is held; with one system loaded that is at once, as before. A
  view is kept until its group shows another system.
- **Galaxy map:** `PoolSpec` and `StockMapSystem` read the body's own group; the rest is step 4.
- **Dev:** `POST /materialize {star | want, group}` (a number, or `auto` for `PoolGroups.Choose`; default: the group
  showing `star`, else 0; a system the other group shows is refused); `POST /park {group | "all"}` and
  `POST /restore {group | star}` (default 0); `GET /status` gains `galaxy.groups` (system, name, load order, slots, bodies,
  the star's luminosity and temperature, the vessels with pid, body, situation and SMA, the parked count),
  `galaxy.lastVesselCheck`, `pool.groups[].system` and, in `star`, `mapStar`, `mapStarGroup`, `mapStarLuminosityW`,
  `mapFlareFor`, `flareMultiplier`, `flareColor`; `/verify-applied` checks every group (top-level figures stay group 0's);
  `/gmap/system-check` compares every loaded group. The other probes stay on group 0 (marked where they must change).
- **Marked for later:** `Double pool step 3:` `Navigation`, `UI/GalaxyContext` (every panel reads it), `GalaxyMapHud`,
  `GalaxyMapMode`'s route; `step 4:` `SystemLoader`, `InFlightReskin.WhyNot`, `GalaxyMapMode`'s "is it loaded" tests;
  `step 5:` `TripCheck`, `TravelTransaction` (`Prepared`, the hop, `RefIndexFor`); `step 3/4/5:`
  `GalaxyScenario.CurrentSystem` and `Materialized`.
- **To check in game** (`python3 tools/ingame/dpool.py load-ts light migrate` on `pgdouble`, then the regression):
  - `load-ts`: G into group 1 with L in group 0 by `/materialize {group: 1}`; group 0's slots, vessels, parked vessels and
    map targets unchanged; `/verify-applied` clean for both; DP4 refusals both ways; `/park` and `/restore` on group 1
    only; G replaced in group 1 and back; group 1's sky built only once `PGSlot40` is focused;
  - `light`: with Kerbin, each star and a planet of each group focused: `Sun.sun`, the flare's star, the flare's spec,
    the luminosity and the flare's AU are the focused group's, and Kerbol's again at the end;
  - `migrate`: the `GROUP` node in `dpool-a.sfs`; the reload confirms every vessel; G and L swapped between groups through
    parking (`dpool-b`); `dpool-a` and `dpool-b` loaded over each other: the groups as saved, the same skins, every vessel
    confirmed in its group, the "hiding group" lines in the log;
  - M1-VERIFY: hiding a group and re-applying both groups during the scenario load, with the new save's vessels already
    built (M1's re-skin on load, now in two groups); F9 across a group change (same path, not scripted);
  - regression: `p4step2.py trips fails gate mapload` 148/148 with group 1 empty, and once with a system in group 1 (home
    ↔ L trips and the map load must leave it untouched; not scripted); `p5step4.py` (the `foreign` sky label).
- **Between steps:** a step 2 save opened by a step 1 build drops the `GROUP` node on its next save; group 1's vessels are
  then parked by the vessel check (by their stamps), not lost.

**Step 4b as built (2026-12-06).** The Tracking Station list (docs/ui/ui-design.md, "Exception: the Tracking Station
vessel list"). Files: Core `Tracking/` (`TrackingTree`, `TrackingText`, `TrackingTypes`, `TrackingNames`, the model types;
34 tests in `Tracking/TrackingTests.cs`) and `TrackingStation/` in the plugin. Outside those, small additions only:
`NavigatorSettings.StockVesselList` and a Settings card (`UI/Panels/SettingsPanel.cs`), the galaxy map's count labels
(`GalaxyMap/GalaxyMapHud.cs`, `GalaxyMapMode.VesselCountLabels`), one dispatch in `Dev/AgentBridgeHost.cs`. Scenario,
`SkinApplier`, `VesselParking`, `ParkedVesselStore` and `SystemLoader` are only called (`Parked.AllVessels/Systems/Get/Remove`,
`SystemLoader.WhyNot/Prepare/Load/VesselsToPark`, `VbidStamping.SystemOf/ReadPid`, `AwayCrew.CrewOf`, `PoolRegistry`).
- **Stock's list hidden, not replaced:** a CanvasGroup (alpha 0, not interactable, no raycasts) on `SpaceTracking.listContainer`
  and on the scroll view's scrollbar. Stock keeps building its rows and selecting them, its frame still takes map clicks under
  the list. Taken away again (stock's list back) when "Stock vessel list" is on, the Mission tab shows, our drawing throws
  (for the rest of the scene) or the scene ends.
- **Our list:** IMGUI in `HighLogic.Skin`, in the rect of stock's scroll view (`sideBarScrollRect`, world corners to screen),
  scaled by `GameSettings.UI_SCALE` through `GUI.matrix`. Row background, selected and hover sprites, type icons, text colours
  and sizes and row height come from stock's row prefab (`listItemPrefab`: its toggle's target graphic, checkmark graphic and
  transition, its `VesselIconSprite.vesselTypeIcons`, its TMP texts). Header: Star and Planet-or-moon pickers (a button that
  opens its choices), All / In KSP / Parked. Under the list: the selection's name and status, and for a parked one the green
  "Fly loads X first, into the free slot." ("in place of Y; its N vessels are parked." while a generated system is loaded).
- **Model:** `TrackingSource` rebuilds the Core inputs on vessel create, destroy, rename, situation and SOI changes, knowledge
  and type-toggle changes, and once a second (statuses, "left KSP 2 h ago"); only rows in view are drawn and OnGUI builds no
  strings. Live vessels follow stock's rules (state vectors known; `MapViewFiltering.CheckAgainstFilter`; the status is stock's
  row text, first letter in capitals). Parked ones: `DISCOVERY/state`, `type`, `sit`, `landedAt` and `PG_PARKED_UT` from the
  node, stock's situation strings with the body's generated name (generated per system on a worker; the catalogue designation
  until then), "Parked · ...". Names are KSP's, not the navigator's renames.
- **Selection:** a live vessel is selected with stock's `SetVessel` on the next frame (as stock's `RequestVessel`), after stock's
  `buildVesselsList` when stock does not know it (vessels restored by a load in this scene; also run once a second whenever a
  live vessel is unknown to stock, which makes their map icons clickable after a galaxy-map load). A parked one clears stock's
  selection. Double-click on the selected row flies, as in stock's list.
- **Patches on `SpaceTracking`** (`TrackingStation/SpaceTrackingPatches.cs`): `SetVessel` postfix (a live selection from
  anywhere drops the parked one; with a parked one kept, Fly and Terminate are unlocked again), `unlockUI` postfix (the same
  after dialogs and UI locks), prefixes on `BtnOnClick_FlySelectedVessel`, `BtnOnClick_DeleteSelectedVessel` and
  `BtnOnclick_RecoverSelectedVessel` that act only with a parked selection. Private members are found by name
  (`StockTracking`); if any is missing, stock's list stays and the log says which.
- **Fly on a parked vessel:** `SystemLoader.WhyNot`, `Prepare` on a worker, `Load` (the Tracking Station path), the notice
  "X left KSP; its N vessels are parked and come back when you load it again." (ScreenMessages, shown again once flight has
  loaded: `TrackingNotice`), the vessel found by pid, stock's `buildVesselsList`, `SetVessel`, stock's `FlyVessel`. No confirm.
  A parked vessel of a loaded system (its body did not come back) says so instead.
- **Terminate on a parked vessel:** stock's dialog and wording (`TerminateMission`, `#autoLOC_481625`/`5050048`/`481626`/`481627`,
  `lockUI` and `OnDialogDismiss` as stock), then `ParkedVesselStore.Remove`, `StartRespawnPeriod` for its crew and a save of
  `persistent`, as stock's terminate. Recover stays locked; Fly and Terminate are locked for parked objects we do not own.
- **Input lock** `PG_TrackingList`: over the list `CAMERACONTROLS`, plus `MAP_UI` only where no stock UI is under the pointer
  (locking `MAP_UI` greys stock's type toggles); over the box `CAMERACONTROLS | MAP_UI`; never `TRACKINGSTATION_UI` (stock locks
  Fly, Recover and Terminate on it). Released when the pointer leaves, when the list hides (F2, galaxy map open, setting,
  Mission tab), on the scene change request and in OnDisable/OnDestroy.
- **"Systems in KSP"** box at the map's right edge: Kerbol and every pool group whose ProxyStar shows a star
  (`LoadedSystems.All`), so group 1 appears once step 2 loads into it. A button points `PlanetariumCamera` at that star.
  Since the merge with step 4, `TrackingList.Leaving` (Fly's note) asks `SystemLoader.GroupFor` which group the load uses
  and counts that group's vessels; Fly reads the load's `LoadOutcome`, and the loader shows the notice itself.
- **The Galaxy Navigator's panel over the list:** IMGUI draws over every canvas, so the list showed through the navigator's
  panel (found in game). While the panel overlaps the list, the list is not drawn and takes no input lock, as stock's list
  was covered by the panel; the Systems in KSP box stays (`NavigatorController.PanelGuiRect`).
- **Galaxy map:** "3 vessels" 16 px under each star whose system holds vessels, live or parked (`VesselCensus`, every 2 s;
  craft, EVAs, flags, unknown objects; not debris, space objects or deployed and dropped parts); hidden once a system's own
  view is up.
- **Settings:** "Stock vessel list" (Tracking Station card), `PG_TRACKING { stockVesselList }` in `PluginData/Settings.cfg`.
- **Dev routes** (`Dev/TrackingRoutes.cs`): `GET /ts-list` (active, filters, type filter, rows with star, body, name, status,
  parked, key and selected, the pickers' choices, selection ours and stock's, stock's button states, scroll, Fly busy,
  Systems in KSP, galaxy map counts); `POST /ts-list {star?, body?, scope?, select?, fly?, stockList?}` (star and body by key
  or label, "all" clears; scope all, inksp or parked; select by pid; `fly: true` presses stock's Fly for the selection, through
  its listener and so the patch for a parked one). A test: `POST {scope: "parked"}`, pick a row's `starKey` and body, `POST
  {star, body, select: key, fly: true}`, then poll `GET /status` until the scene is FLIGHT on that vessel.
- **To check in game:**
  - layout (UI-VERIFY): our list fills the scroll view under the "Tracked Objects" tab and above Fly / Recover / Terminate;
    rows look like stock's (sprites, selected and hover look, icon size, fonts); the box clears the top bar and launcher;
    counts sit clear of the ring labels; content at UI scale 0.8, 1 and 1.5;
  - stock's rows invisible and unclickable, its frame still blocking the map under the list; the type toggles not greyed while
    hovering the list; camera scroll and map clicks blocked over the list and the box, back when the pointer leaves;
  - selection both ways (row → stock's info, orbit and buttons; map icon → our row), double-click flies;
  - a parked vessel found by star and body and flown in one click: notice in the Tracking Station and again in flight, the
    vessel live and focused; a parked vessel of the loaded system; Fly with a trip or swap busy (refused with stock's reason);
  - Terminate on a parked vessel: dialog, removed, crew Missing with stock's respawn, saved; Recover locked;
  - M1-VERIFY: stock's Fly listener runs the patched method; a restored vessel has a map object once stock's
    `buildVesselsList` ran (`SetVessel` targets it); stock's `FlyVessel` index matches the saved order after park and restore;
    the loaded ProxyStar is a map camera target; terminating a parked vessel fires no `onVesselTerminated` (contracts tied to
    it are not told);
  - "Stock vessel list" on and off in the scene; F2; the galaxy map opened over the Tracking Station; the Mission tab in a
    Making History mission.

**Steps 3 and 4 as built (2026-12-06).** In game the same day: `dpool.py where`, `load` (66/66) and `map` pass, as do the step 2 cases (`load-ts light migrate`, 79/79) and `tslist.py` on the merged build. The first `load` run failed only on test assumptions: the filler X (`S420.0.0/136`) holds two vessels in `pgdouble` (now `S420.0.0/1062`, none), a dim star is pickable on the map only close up (the test zooms in until a click selects it), and the landed lander creeps about 0.1 m a minute on its slope (each load is compared with the position just before it).
- **Core:** `Ksp/PoolGroups.cs` gains `HereSource` and `HereSourceFor` (the vessel in flight, the map target in map view and
  the Tracking Station, else home), `There` (the other group; -1 at home), `LoadGroupFor` (the group already showing the
  system, else `Choose`) and `LeftKspNotice`. 4 more tests (`Systems/PoolGroupsTests.cs`; 656 in all).
- **Where you are (step 3):** `Pool/WhereYouAre.cs` is the plan's `PoolGroups.Here()` (another name because Core's
  `PoolGroups` holds the pure rules): `Star()` (DP11: the active vessel's star in flight, the map target's star in map view
  and the Tracking Station, Kerbol elsewhere), `Group()`, `There()`, `System()` / `SystemOf(star)` (home is
  `HomeSystem.Id`), and `TripStar()` (the vessel's star in flight whatever map view looks at: where a trip starts).
  - `UI/GalaxyContext` takes its origin from it, so every panel measures from where you are (Galaxy, Favorites, System,
    the detail pane, Travel); home is the sector centre, as before any load. The Travel tab rebuilds when the origin changes
    and says "from where you are"; the System tab's home notice says "You are in the home system." (it said no system was
    loaded, which stops being true).
  - `Navigation.CannotTarget` refuses only the system a trip would start from (`TripStar`).
  - Galaxy map: the route, the "you are here" ring (label "(you are here)"), the Current button, `/gmap/view current` and
    every distance (`Describe`) start at `WhereYouAre.System()`.
  - Visible change with group 1 empty: at home a loaded system is no longer "current" (P4's D3 fix): the panels measure from
    Kerbol, the System tab shows the home notice, and the loaded system can be the travel destination.
- **Loading into the other group (step 4):** `Swap/SystemLoader.cs`:
  - `GroupFor(star)`: the group showing it (nothing to do), else `PoolGroups.LoadGroupFor` with here =
    `HereGroupForLoad()` (in flight the active vessel's group, whatever map view looks at; in the Tracking Station the map
    target's group; with a single group the Tracking Station may still use it) and Q7's preferred group.
  - **Sticky group (Q7):** `GalaxyScenario` records the group every system is shown in (`SetMaterialized`), in a new
    top-level node of the scenario: `LASTGROUP { SYSTEM { id = <star VBID>  group = g } }`, one entry per system ever shown,
    sorted. A save without it (v2, step 2) records the groups it shows on load. The preference is Core's `Choose` as built in
    step 2: the last group wins only when it is empty (never over an empty group, never the here group).
  - In flight the load is allowed wherever the vessel is (today it was refused in a generated system) and re-skins the there
    group only: `InFlightReskin.WhyNot(active, group)` refuses only a target group holding the active vessel or a loaded
    one; `ClearPoolTargets`, parking, `ResetTerrain` (now logged by sphere name) and the proxy act on that group alone.
  - **The preload gate** (`InFlightReskin.WhyNotNow`, §5, R2) for every load in flight: time warp at 1× ("Stop time warp
    first."), no loaded vessel off the ground below its body's atmosphere top ("Your vessel is flying in an atmosphere.
    Climb above it or land first." / "'X' is flying in an atmosphere near you. Wait until it has landed or is out of
    range."), and `TripCheck.ClearToSaveProblem` (stock's save rules: not under acceleration, not moving over the ground,
    not about to crash, not on a ladder). Landed and splashed vessels may stay: stock packs them on every scene load, and
    `Pack` still packs everything. Today's load at home set warp to 1× itself; now it refuses instead.
  - **No confirm** (owner, 2026-12-06): the map's dialog, `LoadConfirmText`, `ConfirmLoad` and the `confirmLoad` dev action
    are gone. Before a load, the map's note says what it would replace ("Not in KSP yet. Loading it replaces X; its N
    vessels will be parked."); after a load that parked vessels, a toast titled "G is loaded in KSP" says "X left KSP; its N
    vessels are parked and come back when you load it again." (KSP's screen message where the navigator is not up); the
    map's own line says "G is loaded in KSP. X left KSP." "Show on map" therefore loads without asking too.
  - `Load(spec)` returns a `LoadOutcome` (`Ok`/`Error`, `AlreadyLoaded`, `Group`, `Replaced` and its name, `Parked` of
    `ExpectedToPark`, `Restored` of `ExpectedToRestore`, `Packed`, `SpheresReset`, `TargetsCleared`, `Notice`, `Ms`).
    **The Tracking Station list's entry (step 4b):** `internal static SystemLoader.LoadOutcome
    SystemLoader.LoadInTrackingStation(Vbid star)`: refuses outside the Tracking Station, generates the system on the main
    thread (`LoadNow`), loads it by the group rule without asking, shows the notice, and says what it parked.
  - Both paths assign the slots (`SkinApplier.Build`) before parking anything: a system that gets no slots used to leave
    the replaced system's vessels parked under a system still shown.
  - Revert stays blocked after a load in flight (Q6).
- **Galaxy map:** "is it loaded" is `IsLoaded` everywhere (system view, prefetch, frame width, the note, the button);
  `ShowLoadedSystem` draws either group's system from KSP's bodies, so both hand off to KSP's map; a view drawn from KSP's
  bodies whose system left KSP (a load from elsewhere) is dropped, and a generated view of a system loaded since is redrawn
  from KSP's bodies. Q9: a wider ring in the info colour, labelled "Loaded in KSP", on every system a group shows, under
  the "you are here" ring.
- **Vessel stamps:** outside a game load, `VbidStamping.Resolve` prefers the slot showing the VBID now over the saved slot
  (step 2's note): systems move between groups within a session now. A game load is the building of a `FlightState` from
  its node (a constructor patch counts it; decompile: every ProtoVessel of a game load is made there).
- **Dev:** `POST /gmap/load {star, group}` (SystemLoader's path now, generated on the main thread; `group` overrides the
  rule for that load; replies with the outcome), `POST /gmap/load-group {group | auto}` (pins every load, the map's too),
  `POST /gmap/unload {group}` (Tracking Station: parks a group's vessels and hides it), `GET/POST /target`, `POST
  /focus-vessel`; `/gmap` gains `here`, `hereGroup`, `routeFrom`, `lastNotice`, `lastNoticeAgeS`, `loadedMarkers`,
  `systemViewFromKsp`, `systemViewGroup` (and loses `loadConfirm`); `/nav` gains where you are (`here`, `hereStar`,
  `hereGroup`, `there`, `tripFrom`, `originStar`, `originLabel`) and `check` (CannotTarget for a star); `/status` galaxy
  gains `here` and `lastGroups`; `/materialize group=auto` with a star uses `GroupFor`.
- **Tests:** `tools/ingame/dpool.py where load map` (docstring); `p4step2.py mapload` pins its loads to group 0 through
  `/gmap/load-group` (at home the rule would use the empty group 1), so its checks keep their meaning and group 1 stays
  empty for its trips; `p5step7c.py`'s confirm steps are obsolete (its second load now goes into group 1).
- **Marked for step 5:** `TripCheck` (origin, `Classify`, the park list, `DestinationStar`, `LoadedTripStar`, `NameOf`),
  `TravelTransaction` (`Prepared`, the hop, `RefIndexFor`, the park and apply group), `SkinApplier.LoadGroup` (trips, the
  debug swap, the travel probe), `GalaxyScenario.CurrentSystem` / `Materialized` (the trip code; the dev readouts keep
  group 0's). The debug swap and `SwapDebugWindow` stay on group 0 on purpose.
- **To check in game** (`python3 tools/ingame/dpool.py where load map` on `pgdouble`, after `p4step2.py setup` has run on
  `pgtravel`; then `p4step2.py trips fails gate mapload`, 148 checks):
  - `where`: /nav and /gmap as the docstring lists; by eye, the Galaxy tab's "Distances from …" line and the Travel tab's
    distance follow the focus in the Tracking Station and the vessel in flight;
  - `load`: every verdict; by eye the toast over the galaxy map and in flight, and no dialog;
  - `map`: the hand-offs, and R1 by eye on `map-r1-group1-moon.png` and `map-r1-group1-vessel.png` against group 0's;
  - M1-VERIFY: the `FlightState` constructor patch applies, and a quickload, a scene change through the persistent save and
    the main menu's load each confirm every vessel ("Pool vessel check"); a landed vessel in group 0 packed for a load into
    group 1 is put down where it was (`load.landed.*.vesselStill`); CommNet's reset with both groups loaded (R8);
  - UI-VERIFY: the "Loaded in KSP" ring and label around the "you are here" ring; the map's note wrapping at 380 px; the
    toast over the galaxy map (the navigator's canvas sorts above the map's HUD).
- **For the owner:** the sticky group wins only when its group is empty (a stronger rule would take a vessel-less system
  out of KSP even with the other group empty); in the Tracking Station the focused system never leaves KSP, so a load may
  park the other system's vessels where Q3 alone would have replaced a vessel-less focused one; the gate refuses loads in
  flight during time warp or under thrust, where today's load at home set warp to 1× by itself.

**Step 5 as built (2026-12-06).** Travel with two loaded systems (§5). Y is the traveller's system, X the other group's, G
one no group shows.
- **Core** (`Travel/TripKind.cs`): `TripRoute.Classify(origin, destination, loaded, replaceGroup)`, where `loaded` is each
  group's system (index = group, null = empty) and `replaceGroup` the group a load of the destination would use (the
  plugin's rule). §5's `(origin, destination, here, there, replaced)` did not fit home, where both groups are "there", so
  the systems are given per group as Core's `PoolGroups` takes them. Kinds `Insert` and `ReskinInsert` (renamed from
  `ParkReskinInsert`; the traveller record reads the old name). Every destination a group shows is an Insert (home → X or
  Y, Y → X, Y → home); a destination no group shows is a `ReskinInsert` into `replaceGroup`, refused with "KSP has no slot
  group to load the destination into." when there is none. The route gives `HereGroup`, `DestinationGroup` (the group
  showing the destination at arrival), `TripGroup` (that group, or for a trip home the group left), `TripSystem` and
  `OtherSystem` (what that group and the other showed at departure), `ParkedSystem`, `RestoredSystem`, `LoadedBefore`
  and `LoadedAfter`, and `ReplacesOrigin`: true only when the re-skinned group holds the traveller, which the rule allows
  only with one group (`PG_POOL_GROUPS=1`, or a dev pin). Planner, aiming, clearance and `ArrivalOrbit` are unchanged.
  `TripKindTests` rewritten for two groups plus the one-group cases (14 tests), `TripConfirmTests` gained the two-group
  parking lines; 708 Core tests in all (690 before).
- **Traveller format 3** (`Travel/Traveller.cs`): adds `group` (the route's `TripGroup`) and `otherAtDeparture` (its
  `OtherSystem`), both optional; `loadedAtDeparture` is the route's `TripSystem`, the same thing format 2 wrote with one
  loaded system. Format 2's `kind = ParkReskinInsert` reads as `ReskinInsert`; format 3 writes and accepts only the new
  name. Formats 1 and 2 still read (no group); format 4 is refused (`TravellerFormat3Tests`, `TravellerFormat2Tests`).
- **`Swap/TripCheck.cs`:** the origin is the system of the vessel's star's group (`SystemIn`); the route is classified
  against `LoadedSystems` (every injected group); the re-skin group comes from `SystemLoader.GroupForTrip` (the load rule
  with the active vessel's group as here, Q7's sticky group and the dev pin, and, when only the traveller's own group can
  take it, that group); the park list is that group's vessels only (`GroupVessels`, never the traveller) and the gate's
  parking warning names its system; DP4 is asked before anything is parked (`WhyNotLoad`). `DestinationStar`,
  `LoadedTripStar(sc, group, …)` and `NameOf` read the group showing the star. The "not available yet" refusals are gone.
- **`Swap/TravelTransaction.cs`:**
  - `Prepared` generates nothing for a system either group shows (`IsLoaded`);
  - re-skin trips run **in scene** (Q5): backup, pack, park the re-skinned group's vessels, apply, `ResetAndWait` on that
    group, restore, CommNet reset, plan again from the applied specs, skip, insert, commit. The traveller's group is not
    touched, so there is no hop and no reload;
  - **the reload path stays** for a re-skin of the traveller's own group (one group, or a pin: the hop first, as before)
    and as the fallback (`TravelTransaction.ReskinByReload`, dev route `POST /travel/reskin-path {path: scene|reload}`,
    not saved, off by default). `InsertByReload` re-plans from the destination's group;
  - park, apply, terrain and the injected apply rollback act on the route's group; the target is always cleared, the map
    focus only when it points into the trip's group;
  - `RefIndexFor` takes the ProxyStar of the group showing the destination, which must be the route's `DestinationGroup`
    and must show the destination (`TripLog.ArrivalGroup`);
  - any failure before the commit reloads `pg-before-trip`, as before; revert stays blocked (Q6). The "Arrived" toast adds
    "X left KSP; its N vessels are parked and come back when you load it again." when the trip parked vessels.
- **Group 0 on purpose:** the M1 debug swap and `SwapDebugWindow`, and P4 step 0's `TravelProbe` (its routes classify with
  group 0 as the only group: an L → G trip there still re-skins L's group after the hop). `GalaxyScenario.CurrentSystem`
  and `Materialized` remain as group 0's for those and for the dev readouts the scripts read (`currentSystem`).
- **Dev:** `GET /travel` gains `groups` (each group's system), `reskinPath`, `active.group`, and in `check` `hereGroup`,
  `destinationGroup`, `tripGroup`, `replaces`, `replacedName`, `replacesOrigin`, `path`, and in `last` `hereGroup`,
  `destinationGroup`, `reskinGroup`, `arrivalGroup`, `replacesOrigin`, `replaced`, `replacedName`. `POST /gmap/load-group`
  now pins trips' re-skins too.
- **Tests:** `tools/ingame/dpool.py trips` (save `pgdouble`; docstring): eight trips (home → L, L → G across the groups,
  G → home, home → L, L → NEW with NEW replacing G in group 1, NEW → home, home → G back into group 1 with its vessels,
  G → home), each with the plan §7 checks; a failure injected at each step of L → G (backup, pack, skip, insert, commit)
  and of the in-scene re-skin L → NEW (backup, pack, park, apply, terrain, restore, skip, insert, commit); the gate in group
  1 (a trip from there is planned; refused in time warp and with a kerbal on EVA). `p4step2.py trips` and `fails` pin trip
  loads to group 0 so they keep testing one group: home → G is a re-skin in scene that parks L, G → L the fallback with
  the hop and the reload; the count stays 148.
- **To check in game** (`python3 tools/ingame/dpool.py trips` on `pgdouble` after `p4step2.py setup` has run on `pgtravel`;
  then `p4step2.py trips fails gate mapload` on `pgtravel`, 148 checks):
  - every `trips.*` verdict; by eye the "Arrived" toast after `trips.YToNew` names G and its vessels;
  - M1-VERIFY: the in-scene re-skin in one frame with the traveller in the other group: park, apply, `ResetAndWait` on the
    there group, restore and CommNet reset, then the skip and `SetShipOrbit` in the same frame (`trips.YToNew`: the
    restored and parked counts, `.spheres` naming group 1 only, no PQS restart, `.otherGroupUntouched`);
  - M1-VERIFY: vessels restored in the frame of the skip are created at the departure UT and propagate across the skip on
    rails like any other (G's orbiter and lander after `trips.homeToX`: in orbit, and landed where they were parked);
  - M1-VERIFY: the insert from one generated star to the other (`trips.YToX`, 2e13 m): the orbit at insertion equal to
    the plan to 1e-9 and still within 1e-6 once unpacked (`.settled`), no NaN or Krakensbane jumps in the log, the vessel
    on the floating origin;
  - M1-VERIFY: a failure after the apply into group 1 (`trips.fails.YToNew.apply` to `.commit`): the backup reload puts G
    back into group 1 with its vessels and L untouched (`EnsureApplied` per group during the load);
  - M1-VERIFY: CommNet's reset in scene with both groups loaded (R8), every trip;
  - regression: `p4step2.py` 148/148, now with the pin (`trips.homeToG` in scene, `trips.LToG` by reload with the hop).
- **For the owner:**
  - a trip from home to a system no group shows takes the load rule's group: with both groups holding vessels, the one
    loaded longer ago leaves KSP and its vessels are parked (§5's table; nothing asks, the toast says what left);
  - the reload path is kept only as a dev switch and for one-group layouts; say if it should become a setting;
  - `ReplacesOrigin` keeps one-group play (`PG_POOL_GROUPS=1`) able to travel from a generated system to another, with
    the hop and the reload; with two groups it never happens.

**Step 6 as built (2026-12-06): scripts written, not yet run.**
- **Dev routes** (dev builds only, `Dev/DpoolProbe.cs`; one entry in `AgentBridgeHost`'s dispatch chain):
  - `POST /perf/start`, `GET /perf`, `POST /perf/stop`: every frame's interval, the script time of every physics step
    (TimingManager's first to last FixedUpdate stage: §6's "FixedUpdate") and of every frame's Update to LateUpdate,
    Mono's collection count, and the frame cap (`targetFrameRate`, `vSyncCount`). The bridge's `frames` block holds only
    the last 600 frames (about 4 s at 144 Hz) and no step times, so `mem` uses it only as a fallback.
  - `POST /perf/gc`: one forced full collection, timed.
  - `POST /career/subject {body, experiment, situation, biome, submit}`: the science subject KSP keys an experiment on
    for a body (id, title, science), optionally submitting data first.
  - `GET /compat/eve`: EVE's live cloud layers by reflection (body, resolved body, texture name and whether it is alive,
    shell mesh); `GET /compat/scatterer`: each pool slot's planets-list entry as configured and live (main sun, load
    distance, sun colour), the sun and colour our emitter should give it, and the live sky manager's sun and parent.
- **`dpool.py mem`** (pgdouble on Almost-Stock, about 35 min; `--quick` about 10): §6 measurements 3-5 as listed in the
  docstring. The loaded group 1 is the largest system of sector 420.0.0 (S717, 29 bodies; `--mem-star` changes it).
  Budgets checked: `mem.budget.memory` (Unity plus Mono with group 1 loaded and its sky built, Tracking Station, at most
  250 MB), `mem.budget.frames.orbit` and `.landed` (p50 and p95 frame interval within 2 %), `mem.preloads.slope` (at
  most 0.5 MB of Mono per preload over the second half), `mem.trips.flat` (Mono per round at most 10 MB, a knob).
  With the frame rate capped (vsync or a target rate), the interval cannot show a cost: the step and update times can,
  and the verdict says when the rate was capped. Expected from P4: the preload slope may fail on the known in-scene
  growth (150–250 MB per 20 swaps, given back at the next scene change); the script also reads Mono after a scene change.
- **`dpool.py career`** (about 10 min): the bridge can start a new career game (`actions/new-game`, from the main menu),
  so the script makes `saves/pgcareer` when it is missing (it saves and leaves pgdouble, starts the game, sets
  pgdouble's seed with `POST /galaxy`) and loads pgdouble again at the end. Contracts are read from the saved file after
  30 days at the Space Center, with group 1 empty and with G loaded and reached (every key the 1.12.5 contracts save a
  body under); the home guards' lists; progress trees; R5 and Q7 through crew report subjects (`career.r5.otherSlot`
  records R5's two names, `career.q7.sticky` and `career.q7.backInGroup0` the sticky group's effect).
- **`dpool.py mods`** (about 10 min per install): run with `KAB_KSP_DIR` and `KAB_COMPAT_DATA` pointing at Looks-EVE or
  Looks-Scatterer. Copies Almost-Stock's pgdouble into the install when it has none (`PG_DPOOL_SOURCE` overrides), and
  says so. R3 and R4 as in the docstring; the shots `mods-eve-before-*` against `mods-eve-after-*` and `mods-scat-*`
  are for a person to judge.
- **To check in game:** every `mem.*`, `career.*` and `mods.*` verdict; by eye the R3 and R4 shots; M1-VERIFY: Timing0 and
  Timing5 bracket every default-order script (the step and update times), Scatterer reads a new `Atmo` node later in the
  same scene (`mods.scat.group1.sameScene`), a vessel put in orbit of a group 1 planet by `SetShipOrbit` records orbit
  progress there (`career.progress.flight`, a RECORD).
- **Not done here:** DP9's "Keep two systems loaded" setting (Q8 kept it, default on) is in no step; build it or drop it
  once `mem` has run.

**Step 6 measured in game (2026-12-06).** Save pgdouble, Almost-Stock, RTX 4080, 144 Hz monitor with vsync (frame
intervals at 6.94 ms are the vsync cap, not work). Group 1 loaded with the largest generated system of sector 420.0.0
(S717, 29 bodies), the player in group 0 (L).
- **Memory** (`mem`): 93.8 MB for group 1 loaded with its sky built (Unity 36.0, Mono 57.8), in the Tracking Station;
  budget 250 MB. **Trips:** Mono after a GC per round of L → G → home → L: 1334.9, 1319.2, 1320.0, 1321.4 MB (flat).
  **Preloads in flight:** 20 of 20 loaded; Mono grows 3.2 MB per preload over the second half (budget 0.5), 1310 MB
  after a scene change against 1341.6 after the last preload: the known growth within one flight scene, given back
  at a scene change. **GC:** forced collection 175 → 184 ms (median of 3); Mono collections in 300 s: 3 and 3.
- **Career** (`career`, save pgcareer): 12/12. No contract names a pool body with group 1 empty or loaded and reached;
  97 progress trees for 97 bodies; R5 as expected (a body shown in group 1 has its own subject, `crewReport@PGSlot41…`);
  Q7's sticky group brings L back into its last group and its science with it.
- **Frame time** (`mem`, then `tools/ingame/dpoolprof.py` and `dpoolab.py`): with group 1 loaded, in orbit the physics
  step went 1.38 → 1.61 ms and Update to LateUpdate 2.46 → 3.00 ms (p50); the frame interval stayed at the vsync cap.
  A Harmony timer on every Unity message method (`Dev/MethodTimer.cs`, `POST /perf/methods`) put the extra time in
  stock's per-body components (MapObject/ScaledMovement, OrbitRendererBase, ScaledSpaceFader, MaterialSetDirection,
  AtmosphereFromGround, Planetarium.FixedUpdate, PQS and OrbitDriver steps) and our cloud overlay and ground mods
  (about a quarter). **Dormant groups** (`Pool/DormantGroups.cs`): a group nobody is in or looking at switches off its
  bodies' scaled-space work; in orbit Update to LateUpdate is 2.53 (empty) / 2.95 (loaded, awake) / 2.72 ms (loaded,
  dormant); the physics step stays at about +0.2 ms (stock orbit stepping). A typical 3-body system costs about a tenth.
  Landed runs were unusable for this A/B: frame times swung between visits with heavy builds running on the same PC
  (`tools/ingame/landdrift.py`: calls per frame constant, every method slower per call, a rover on Kerbin the same).
- **Found on the way:** our pebbles and rocks cost about 1.9 ms per landed frame; cut to 0.33 + 0.22 ms (merged, same
  drawing, collider counts unchanged in `rockdrive.py`). Loads in flight no longer refuse time warp: rails warp goes on,
  physics warp is stopped by the load (`dpool.py load-warp` 8/8; owner, 2026-12-06).
- **Still to run:** `mods` on Looks-EVE and Looks-Scatterer. **DP9's setting:** not built; the owner: "Does not seem
  necessary rn, lets see if we can fix the issue first" (dormant groups were the fix).

**Step 7 as built (2026-12-06): built and compile-checked (both bridge builds, Core 708/708, golden OK), not yet run in
game.** A load into the other slot group no longer freezes the game: it runs as a job a little each frame, with nothing
packed.
- **Why a slot is split too.** KSP.log of 2026-12-06 (S717, 30 slots into group 1): a solid body costs 27-31 ms in one
  frame (PQS rebuild 8-11 ms, scaled mesh about 13.5 ms, map caches 3.5-5 ms), and the terrain preparation blocked the
  main thread 75-90 ms. One slot per frame alone would still give 30 ms frames.
  - `Pool/BodyReskinner.cs`: `Apply` is now `BeginApply` (steps 1-10: physics, parent, unpark, PQS), `ApplyScaledStage`
    (11, the scaled mesh) and `FinishApply` (12-14: names, map caches, final). `Apply` calls the three in a row, in the
    same order as before, so the one-frame path, trips, `EnsureApplied` and the debug swap are unchanged. After
    `BeginApply` the body's physics is complete; what is left is drawing (scaled mesh and scale, name, orbit line colours,
    map zoom limit), a star's child orbits, warp limits and `CurrentId`. `DropPrepared` forgets terrain handed to a slot
    whose apply did not finish.
  - `Swap/TerrainPrep.cs`: `PrepareAsync` builds surfaces, fields and scaled-mesh vertices on a worker and hands each
    slot's results over just before that slot's apply. The surface-repair cache is per caller (the worker has its own).
- **The job** (`Swap/SplitLoad.cs`, a `KSPAddon` that lives across scenes; one job at a time):
  1. terrain on the worker (the dev route's own load also generates the system on a worker first); nothing in KSP changes
     up to here, so a refusal leaves everything as it was;
  2. **the park frame**: in flight `ClearPoolTargets` and `InFlightReskin.Park` (its own failure restores what it parked,
     as before), in the Tracking Station `ParkPoolVessels`; stale `inverseRotation` cleared; **the group recorded empty**
     (`SetMaterialized(g, null)`); revert blocked (flight, Q6); `ScaledLooks.Hold` and `SkinApplier.BeginSplit` (so
     `StarSpecOf`, Scatterer's sun colour, answers with the system being applied);
  3. each body in three stages, parents first; the group's unused slots hidden one by one, children first;
  4. flight: `ResetAndWait` on each shown sphere of the group, one per step (logged in `InFlightReskin.ResetTerrain`'s
     format); this system's parked vessels restored one at a time;
  5. **the record frame**: `SetMaterialized(g, system)`; the texture jobs start; flight: the CommNet reset; the notice;
     the locks lifted. The log line has the one-frame path's format plus "split over N frames (longest frame of work ...)".
  - Each frame runs steps until a budget would be passed (`BudgetMs`, 10 ms; at least one step a frame; the next step's
    cost is guessed from the most that kind of step took so far in the job), inside one `FarColliderGuard.Batch`, so the
    collider guard rebuilds once at the end of every frame that showed a body, before the next physics step. Expected
    (UNVERIFIED): frames of 8-16 ms of work; a 30-slot system in about 100 frames (under 2 s at 60 fps).
  - **Why recording the group empty at the park frame:** from then until the record frame the save agrees with KSP at
    every frame: the group shows nothing, the replaced system's vessels and this system's are parked (a vessel restored
    in step 4 is parked again by the next vessel check, `Reconcile`, because the slot map is empty). A save that slips past
    the locks, or a scene change in the middle, therefore leaves a consistent game: the next scene's
    `SkinApplier.EnsureApplied` hides the half-applied group. Nothing then reads the group as loaded mid-job: `IsLoaded`,
    the galaxy map's view of the replaced system (dropped at once), the "Loaded in KSP" rings, the sky view, `SpecOf`.
  - **Failure** after the park frame (a step throws): vessels restored so far are parked again, the group hidden and
    recorded empty (`SkinApplier.ParkGroup`), every vessel of both systems stays parked in the save; the other group and
    the player's vessel are never touched. A scene change mid-job stops it without a rollback (above). The outcome says
    "Loading X failed; see the log." or "Loading X stopped: ...".
- **Callers.** `SystemLoader.Load(spec)` starts a split load whenever `SplitLoad.WhyNot()` is null (switched on, the runner
  exists, the re-skinner is a `BodyReskinner`, flight or Tracking Station) and returns a `LoadOutcome` with `Pending`
  true, which fills in as the job runs (`Split`, `Frames`, `LongestWorkMs`, `WallMs` are new). Otherwise, and with the dev
  switch off, the one-frame path runs as before (with its gate). The galaxy map keeps "Loading into KSP…" and its button
  hidden until the outcome is final, then shows its line; the Tracking Station list's Fly on a parked vessel waits for
  the job (`flyStage` 4) and then flies as before. `LoadNow` (the dev route and `LoadInTrackingStation`) stays one-frame
  unless asked to split.
- **The gate (§5, `InFlightReskin.WhyNotNow`) is asked by the one-frame path only.** Every row guards the pack and the
  unpack hold that path puts every loaded vessel through: a plane put on rails in the air, a vessel packed under thrust or
  moving over the ground, a kerbal on a ladder (stock's clear-to-save rows are exactly the states where packing is
  unsafe). A split load packs nothing, holds no unpack, never touches the vessel's own group and leaves physics warp
  running, so none of the rows guards anything; it keeps `InFlightReskin.WhyNot` (the target group holds neither the active
  vessel nor a loaded one). Time warp: rails and physics warp both go on.
- **Locks while a job runs** (from its start to its end; message "A system is loading into KSP. Wait a moment.",
  `SplitLoad.BusyMessage`):
  - quicksave (F5, Alt+F5) and quickload (F9 and its hold, Alt+F9's list): prefixes on `QuickSaveLoad.quickSave`,
    `quickLoad` and `SpawnQuickLoadDialog` refuse them with the message (an input lock would swallow the key silently);
  - autosave and the ways out of flight that ask stock's clear-to-save (the pause menu's save-and-exit, the vessel
    switcher, `GoToAndFocusVessel`): `FlightGlobals.ClearToSave` returns `ORBIT_EVENT_IMMINENT` and
    `GetNotClearToSaveStatusReason` gives the message; the autosave then tries again after its short interval;
  - the altimeter's Space Center and Recover buttons and switching to an unloaded vessel (`FlightGlobals.setActiveVessel`,
    map view's Switch To): refused with the message; switching to a loaded vessel stays allowed;
  - the pause menu (Save, Load, Revert, the exits): an input lock on `PAUSE` (Escape shows the message); revert is also
    blocked from the park frame on;
  - the Tracking Station: an input lock on `TRACKINGSTATION_UI` greys Fly, Recover, Terminate and the exit; stock's
    `FlyVessel` (its Fly, a double-click on a map icon or a row) is held and flies once the job ends
    (`TrackingList.FlyWhenLoaded`; a vessel the load parked is reported instead);
  - trips (`TravelTransaction.WhyNotNow`, `TripCheck`), the debug swap and another load: refused with the message; a
    running trip or swap refuses a load as before. Re-skin trips keep their one-frame path in scene.
  - Any save that still gets written is counted and logged (`GamePersistence.SaveGame` prefix), not refused: it is
    consistent (above).
- **What reads the half-applied group, and what was done** (from the park frame to the record frame):
  - map view and the Tracking Station: its bodies are shown as they are applied (each consistent after its first
    stage), 1e13 m or more from the player; the map focus and (flight) the vessel's target are put back if they move onto
    the group (`KeepOff`);
  - the Tracking Station list and "Systems in KSP": `LoadedSystems` leaves the group out (`SplitLoad.LoadingGroup`);
  - the galaxy map's system view, its rings, the sky, `ActiveStar.SpecOf`, the panels: read the scenario, which records
    the group empty;
  - `VesselCensus`: counts every vessel once, parked or live, at every frame;
  - CommNet: the group's occluders keep their old radii until the reset at the end, as during the one-frame path's frame;
    no vessel is in the group;
  - `DormantGroups`: everything stays awake while a job runs (as for trips and swaps);
  - EVE: the clouds are emitted once, after the job (each emit runs EVE's `Setup()`);
  - contracts: the home guards keep them off pool bodies (unchanged).
- **Dev** (`Dev/SplitLoadRoutes.cs`, one entry in `AgentBridgeHost`'s chain): `GET /split-load` (the switch, the budget,
  the running and the last job: state, slots done of total, frames, work per frame, the longest frame of work and where,
  the longest frame interval, wall time, the terrain worker's time, parked, restored, spheres, hidden slots, frames on
  which the active vessel was packed, saves refused and written, the outcome); `POST /split-load {mode: split|oneframe,
  budgetMs, delayFrames}`; `POST /split-load/try-save` (stock's quicksave while a job runs, refused otherwise so it never
  saves; and what clear-to-save says); `POST /gmap/load {split: true}` starts a split load and replies pending. Without
  `split` the route keeps the one-frame path: `dpool.py load`'s Tracking Station part, `load-warp`, `mem`, `tslist.py`
  and `p4step2.py` read the final outcome from its reply. `GET /gmap` gains `splitLoad`, and `workerBusy` is true while
  the map's own load is pending, so the scripts' settle waits for it.
- **Test:** `python3 tools/ingame/dpool.py split` on `pgdouble` (after `p4step2.py setup` on `pgtravel`, as `load`), about
  10 min. Its docstring lists the checks: in flight in group 0, X replaces G and G comes back by split loads (job done,
  `split.*.longestWork` at most 20 ms of work in a frame, `split.*.longestFrame` within 20 ms of a quiet sample's longest,
  the vessel never packed, nothing packed, group 0 untouched as in `load`, parked and restored counts, revert blocked, no
  save written, no exceptions); the one-frame path's longest frame RECORDed for comparison; a quicksave during a stretched
  split load refused (`split.save.*`); in the Tracking Station a split load of X into group 1, then Fly on G's parked
  orbiter in our list (`split.tsFly.*`). Regression: `dpool.py load` (its flight part now runs through split loads: the
  same log lines, "packed 0", the landed vessel not packed at all), `tslist.py`, `p4step2.py mapload`.
- **To check in game:**
  - every `split.*` verdict; by eye, nothing visible changes in the player's system during a load, and the map's line and
    the toast come at the end;
  - M1-VERIFY: a physics step and a rendered frame between a body's first and last stage are harmless (it is shown with
    its new physics and PQS but its old scaled mesh and scale, name and line colours for a frame or two; a star's children
    keep their old mean motion until its last stage), and so is a frame between the park frame and the first body (the
    group's bodies unchanged, its vessels gone);
  - M1-VERIFY: the collider guard's rebuild at the end of each frame's work keeps far colliders off before the next
    physics step (the `Batch` scope closes inside the job's `Update`);
  - M1-VERIFY: `ScaledLooks.Hold` across many frames (texture jobs start at the record frame); `ResetAndWait` on a group's
    spheres spread over frames brings terrain up when a vessel arrives later (P0.10, per sphere now);
  - M1-VERIFY: vessels restored one per frame while the group is recorded empty are fine on rails (they are 1e13 m away)
    and are confirmed by the next vessel check once recorded;
  - M1-VERIFY: the locks: F5 and F9 reach the patched `quickSave`/`quickLoad`; the autosave tries again shortly when
    clear-to-save says `ORBIT_EVENT_IMMINENT` (no stock caller treats it specially; only `TimeWarp` sets it); the `PAUSE`
    lock keeps the pause menu shut in flight and in the Tracking Station; `TRACKINGSTATION_UI` greys stock's buttons
    including the exit; map view's Switch To and the vessel switcher reach `setActiveVessel`; the Fly button and a map icon's
    double-click reach `SpaceTracking.FlyVessel`;
  - M1-VERIFY: a scene change in the middle (not reachable through the locks; forced from the bridge) leaves the next
    scene's `EnsureApplied` hiding the group and `Reconcile` parking the vessels restored before it ("Pool vessel check");
  - the Mono collections the terrain worker's allocations may set off during the job, and after it the texture jobs and
    their uploads (`ScaledLooks` applies every finished job in one frame): `split.*.afterTextures` RECORDs the longest
    frame in the 4 s after each job; these exist after a one-frame load too.
- **For the owner:**
  - (as first built; changed by the tuning below) the park frame parked every vessel of the replaced system in one frame,
    and every finished texture job was applied in one frame;
  - re-skin trips still apply in one frame inside their pack (they need it for the skip and insert); a trip could later
    preload by a split load and then insert;
  - Q4 (automatic preload) can be revisited now that a preload no longer freezes the game;
  - a save that slips past the locks is logged, not refused (refusing inside stock's save-then-leave paths would leave
    them half done); say if it should be refused anyway;
  - revert is blocked from the park frame on, also when the load then fails (the group and its vessels have changed).

**Step 7 measured and tuned in game (2026-12-06, Almost-Stock, pgdouble).** The first run (`dpool.py split`, coordinator,
r17) passed every behaviour check but not the frame budget: the job's longest frame of work was 129.7 ms (X into group 1
in flight), 51.5 ms (G back), 80.1 ms (Tracking Station) and 101.6 ms (Fly on a parked vessel); the longest frame intervals
141, 78 and 154 ms. Attributed with new dev readouts (below), then fixed:
- **The record frame (118, 43 and 96 ms of "Record")** was a Mono collection. KSP runs Unity's incremental collector
  (`boot.config`: `gc-max-time-slice=3`; `GarbageCollector.isIncremental` true), and a forced full collection takes about
  210 ms with KSP's 1.5 GB heap. At the record frame every held texture job started at once: 10-30 workers allocating 30-100
  MB each (colour, heights, normals, cloud noise in doubles, mip levels), faster than the incremental collector works, so it
  stopped every thread to finish. Fixes:
  - `ScaledLooks` builds two texture jobs at a time (`MaxWorkers`; each already spreads its rows over every core, so this
    costs no time overall) and skips a waiting job whose slot was re-skinned meanwhile;
  - Core `Imaging/Buffers`: the texture builders (`SurfaceTextures`, `CloudLook`, `GiantLook`, `Dxt`'s mip levels) rent their
    scratch arrays and give them back; what a builder returns is still new. `ScaledLooks` lets the pool go after 15 s without
    texture work. Core test `BuffersTests`: a build from reused (dirty) arrays equals a fresh one. After it: no collection in a
    whole load in most runs (0-1 in the window, against 3-6 before);
  - tried and dropped: pausing the collector during the job (`GarbageCollector.GCMode`): the held-back work came due at the
    job's end as a 90-200 ms stop.
- **"CommNet" as the longest frame** was the same record frame: the job reads each frame's interval one frame later.
- **Parking (26.5 ms)** parked every vessel in one frame. In flight it is one vessel a step now (5-10 ms each), the group
  recorded empty first with the replaced system's terrain pin taken before (`VesselParking.Park(…, surfacePin)`, so the pin
  is that system's own, not the current version), and a vessel that cannot be parked puts the others and the record back
  (`GalaxyScenario.RestoreMaterialized`, same load order). In the Tracking Station a step parks as many as fit in the budget
  (about 5 ms each there): every frame in which vessels go or come costs 70-130 ms there in stock code outside our scripts
  (the dev routes `/park` and `/restore` reproduce it in one frame with our list on or off; the scripts' time of that frame
  holds it, no timed Update method does), so fewer such frames are better. Restores likewise (one a step in flight, 13-17
  ms each; as many as fit in the budget in the Tracking Station, about 9 ms each: all three in one step made a 27.7 ms
  step).
- **The cost outside the steps (Tracking Station, 80 ms with 10 ms of steps)**: the collider guard's rebuild ran at the end of
  every frame that touched a body (8-20 ms there; 20 ms after seven hides). It now runs once, in a step of its own after
  the spheres (`Colliders`), as the one-frame apply does; why the bodies' colliders stay safe until then is in
  `SplitLoad.RebuildColliders` (M1-VERIFY).
- **After the job: texture applies of up to 132 ms.** A job's maps took 0.3-11 ms; its cloud layer the rest: each shell
  sorted 16,000 vertex lengths and normalised them on the main thread (5-12 ms for the sort alone, two shells for a deck),
  slower still while the texture workers ran. Now `ScaledLooks` applies one piece a frame (a job's maps, then its clouds;
  `AppliesPerFrame`), and a shell of one of our scaled meshes is the reference geosphere's unit directions times a radius
  measured on the terrain worker (`TerrainPrep` → `BodyReskinner.ShellRadii`), with its triangles and UVs from the
  reskinner's cache: 1.4-3.5 ms a shell (measured).
- **The sky** allocated its 16.8 MB far cubemap in the record frame (`SkyRenderer.Want`); it is made in the first upload step
  now.
- **Dev readouts added:** `/perf` and `/perf/stop` give the 12 longest frames with the frame number, whether a Mono
  collection fell into it and the scripts' (Update to LateUpdate) and physics steps' time of that frame; `/perf/methods`
  gives each method's longest call and its frame (`sort: max`); `GET /split-load` gives a job's collections, the longest
  collider rebuild, `longFrames` (every frame of work over 20 ms with its steps, the rebuild and collections; also logged),
  the start and end frames, the collector's mode, the texture queue and the scratch pool; `POST /split-load` takes
  `textureWorkers`, `texturesPerFrame`, `scratchPool`. Texture applies log their phases when over 10 ms; cloud layers their
  time and frame.
- **Results after the tuning** (`dpool.py split load load-warp`, r18 and r19):
  | | first run (r17) | tuned |
  |---|---|---|
  | X into group 1 in flight: longest frame of work / longest frame | 129.7 / 141 ms | 13.8 / 23.0 ms (quiet sample up to 28 ms) |
  | G back in flight | 51.5 / 78 ms | 13.7 / 22.7 ms (quiet 9.1 ms) |
  | X in the Tracking Station | 80.1 / 154 ms | 14.2-14.4 / 150-152 ms (RECORD: stock's reaction to vessel changes) |
  | Fly on a parked vessel (Tracking Station) | 101.6 ms of work | 14.4 ms |
  | 4 s after a load (texture phase; RECORD) | 31-66 ms | 42-62 ms (texture applies now 0.3-8 ms each; the rest not attributed yet) |
  | the one-frame path, for comparison | | X 329 ms, G 794 ms in one frame |

  In flight the job's own work stays at 13.5-15 ms a frame (stage 2 of a solid body, 13.5 ms, is the heaviest step; a
  restore 13-17 ms). The Tracking Station case records its longest frame instead of judging it (`split.ts.longestFrame`):
  the stock cost of a frame with vessel changes is there after a one-frame load too.
- **Still open:** frames of 40-60 ms in the seconds after a load, outside the job (texture applies are 0.3-8 ms now; the CommNet
  reset's first network update took 27 ms once, flight, method timer; the sky's upload steps up to 15 ms); a single restore of
  a big vessel can pass 15 ms; under the method timer every frame is slower, so it is for attribution only.
- **After merging the texture plan and surface version 4 (2026-12-07, `b08b8d2`):** `dpool.py` all pass but the split
  frame budget, in two runs: the job's longest frame of work 26.4 ms at `Slot1solid` (was 13.5 ms for that stage; target
  20) and the longest frame while loading 33 ms (quiet 9.9 ms + 20 slack). Something from the merge, most likely the
  version 4 landform setup or the ground materials, roughly doubled one stage of a solid body's load. One hitch of about
  three frames at 120 fps, so not blocking (owner: "would 30ms really matter over a 20ms budget?"); still open: attribute
  it, then split the stage if needed.
  Results: `/home/ayd/Desktop/Procedural Galaxies/test-output/regress/merge-2026-12-07/`.

**Where it fits:** after P4 step 3 (cruise), before step 5 (the Travel tab). Step 5 builds the confirm window and the D3
origin fix, both of which change here; doing them after the double pool means building them once.

## 8. Proposed decisions and open questions

**Proposed decisions.**
- **DP1** Layout v3 is v2 plus a mirrored group appended (slots 40–79). Limits count one group, so mapping, golden and
  versions other than `PoolLayout.Version` stay as they are.
- **DP2** Groups are fixed blocks of slots. Here and there are derived from the view star and never stored.
- **DP3** The second star sits on the same 1e13 m orbit, opposite (mean anomaly π), with the same SOI rule and its
  orbit line hidden.
- **DP4** A system is shown by at most one group and never moves between groups while loaded.
- **DP5** The save keeps group 0's keys where v2 writes them and adds `GROUP { index = 1 }`, plus `loadOrder` per
  group. v1 and v2 saves load as a prefix.
- **DP6** Loads go into the there group; at home and in the Tracking Station, an empty group, else the one loaded
  longer ago, with a confirm naming what leaves KSP.
- **DP7** Trips between home and loaded systems, and between the two loaded systems, are insert trips. Re-skin trips
  replace the there group and lose the hop.
- **DP8** Preload explicitly and at "Review trip", never silently. Split it over frames later.
- **DP9** Group 1 is always injected; using it is a setting ("Keep two systems loaded", default on). Turning it off
  keeps group 1 hidden; saves stay compatible because the layout is the same.
- **DP10** Three sky views, the there view built only when needed.
- **DP11** "Where you are" is the view star everywhere (P4's D3, extended to the Tracking Station and map view).
- **DP12** `PG_POOL_SLOTS` applies per group; a new `PG_POOL_GROUPS=1` override is for measurements.

**Questions for the owner.**
1. **Q1 When:** after P4 step 3 and before step 5, as proposed, or after P4?
2. **Q2 Placement:** opposite Kerbol, as you suggested, or 90° if map view from one system into the other jitters (R1)?
3. **Q3 Which system leaves KSP** at home and in the Tracking Station: automatic (empty group, else the one loaded
   longer ago) with a confirm, or does the player pick?
4. **Q4 Preload:** only explicitly and at "Review trip", or also automatically when the there group holds no vessels?
5. **Q5 Re-skin trips:** keep the flight reload, or run them as preload plus insert in scene, now that the traveller's
   group is never touched?
6. **Q6 Revert** after a preload of the other group: keep it blocked, as map loads are today, or allow it?
7. **Q7 Career keys (R5):** accept two slot names per body, prefer a "sticky group", or decide O11 (subjects keyed by
   VBID) now?
8. **Q8 Memory:** is about 150 MB for a second live system acceptable, and should DP9's setting exist?
9. **Q9 Galaxy map:** should loaded systems get their own marker beside the "current" ring, now that "current" means
   where you are rather than what is loaded?

**Answers (recommended 2026-12-06, accepted by the owner the same day: "All good").**
1. **Q1:** now, before P4 step 3 (cruise). The double pool rewrites trip classification; cruise built afterwards is built
   once, on the new model.
2. **Q2:** opposite (mean anomaly π), behind one constant; test R1 in step 1 and fall back to 90° if map view jitters.
   90° only gains √2, so it is a fallback, not a fix.
3. **Q3:** automatic with a confirm: an empty group, else one holding no vessels, else the one loaded longer ago; never
   the here group. Picking by hand adds UI for a choice few players care about. **Changed 2026-12-06 (owner: "Isnt even
   the current confirmation too much?"): no confirm.** The load happens at once and a notice that blocks nothing says
   what left: "X left KSP; its N vessels are parked and come back when you load it again." Nothing is lost by parking,
   and the here group is never replaced, so only vessels in some other system are ever parked. Today's galaxy-map
   dialog goes too (step 4).
4. **Q4:** explicit and at "Review trip" only. An automatic preload freezes the game for up to about 0.5 s at moments
   the player did not choose; revisit when the split preload (step 7) exists.
5. **Q5:** in scene (preload plus insert), no flight reload: the reload existed because the traveller's own system was
   re-skinned, which no longer happens. Keep the reload path as a fallback if the in-scene path fails its tests.
6. **Q6:** keep revert blocked after a preload for now; allow it once a test shows revert restores both groups.
7. **Q7:** "sticky group" now (a system goes back into the group it last used when that group is free); O11 (subjects
   keyed by VBID) in P4's career step.
8. **Q8:** yes, about 150 MB is acceptable (budget 250 MB); keep DP9's setting, default on, for low-memory machines.
   Step 0 measures first.
9. **Q9:** yes, a small "loaded in KSP" marker on both loaded systems, apart from "you are here"; it also explains why
   only loaded systems hand off to KSP's map (owner question, 2026-12-05).

