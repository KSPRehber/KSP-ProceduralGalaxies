# P3 research: pool size from the generated distribution

> Written for P3 (2026-11-30). The numbers come from `tools/research/PoolStats` (generatorVersion 1, `ScaleProfile.Stock`); `run-100k.txt` there is the raw output. Plan built on it: `docs/p3-plan.md`.

generatorVersion 1, `ScaleProfile.Stock`. Tool and raw output: `tools/research/PoolStats/Program.cs` and
`tools/research/PoolStats/run-100k.txt` (usage in `tools/research/README.md`).

## 0. Answer in short

- Systems are smaller than the old "12 planets + 30 moons" guess suggests at the median, but not in the tail. For F/G/K stars
  (the systems players will pick): p50 8 bodies, p95 24, p99 29, max 41. For all stars: p50 4, p99 22, max 39.
- The generator caps: at most 10 planets (F/G/K `Int(1,10)`), at most 8 moons on one planet (gas giant `Int(2,8)`),
  at most 1 companion. The current `PoolLimits` default (12/30/8) never bites by count, but it has no archetypes.
- **The template split decides the slot count, not the body count.** If one atmosphere-capable solid template can also show
  airless bodies (AFG switched off, which `BodyReskinner` already does), only four templates are needed: star, giant,
  solid, ocean.
- **Moons must re-parent at re-skin.** With today's rule (each planet slot owns fixed moon slots, `SkinApplier.Build`) the same
  coverage needs 54–72 slots instead of 36–40.
- **Proposal (V2, 40 slots):** ProxyStar 1, companion 1, solid planets 8, ocean planets 2, giant planets 8, moons 20, with planet
  slots before moon slots and moons re-parented to any planet slot. Fits 99.26 % of F/G/K systems and 99.90 % of all systems.
  Misfits lose a few moons, almost never a planet. A 34-slot variant fits 97.0 % F/G/K (p95 sizing).
- **Save compatibility:** keep v1's two slots as the first two slots of v2 (same role, template, parent). Then v1 saves can be
  accepted as a prefix. As a generic safety net, park every pool vessel by its `PG_BODY` stamp when the layout is not compatible.
  Today's refusal leaves those vessels bound to hidden slots.

## 1. Method

- Sampling. Positions come from the disc density: radius ~ Gamma(2, 8500 ly), height ~ Laplace(1000 ly), so the sample is
  population-weighted. A uniform star is then drawn from the sector there. Seeds `Kerbal` (92678FBC1719A9CB), 0xDEADBEEF and
  0x0123456789ABCDEF.
  - Main sample: 100 000 stars per seed at density 1000 (300 000 in total).
  - Extra samples: 100 000 at density 300, 100 000 on the home ring (R 26.5–28.5 kly) and 100 000 in the inner disc
    (R 2–6 kly, metal-rich, most giants).
  - F/G/K-only samples: 300 000 population-weighted and 100 000 inner disc.
- Each system goes through `SystemGenerator.Generate`, then `KspMapper.Map` with `PoolLimits(100000, 100000, 100000)`. The
  ProxyStar SOI stays at 4e12 m (a layout fact, not a pool count). All counts below are **after mapping**, i.e. what would
  actually be materialized.
- Density has no effect, as expected: a star's system depends only on its own address, and density only changes how many
  indices a sector has. The density-300 and density-1000 tables agree to within sampling noise.
- Location matters a little: the inner disc has more gas giants (metallicity), so F/G/K p99 is 30 bodies there against 29.
- Star mix (population-weighted): brown dwarf 37 %, M 46 %, K 8.9 %, G 2.4 %, F 1.9 %, A 1.6 %, B 2.2 %, O 0.2 %. Primary
  kind: white dwarf 3.9 %, neutron star 0.3 %, black hole 0.1 %, giant 0.1 %.
- Companions:
  - none 73.0 %;
  - contact (drawn, not a body) 0.7 %;
  - orbiting 22.9 %. Only 17.6 % of all systems get a companion *body*: 23 % of orbiting companions do not fit inside the 4e12 m
    ProxyStar SOI and are dropped as background stars;
  - wide 3.4 %.

## 2. Distributions

### 2.1 Bodies per system (mapped)

Columns: mean / p50 / p90 / p95 / p99 / p99.9 / max.

| Quantity | All stars (n 300k) | F/G/K (n 300k) | F/G/K inner disc (n 100k) |
|---|---|---|---|
| Stars that are bodies (primary + orbiting companion) | 1.18 / 1 / 2 / 2 / 2 / 2 / 2 | 1.30 / 1 / 2 / 2 / 2 / 2 / 2 | 1.29 / 1 / 2 / 2 / 2 / 2 / 2 |
| Planets | 2.54 / 2 / 6 / 6 / 9 / 10 / 10 | 4.78 / 5 / 9 / 10 / 10 / 10 / 10 | 4.82 / 5 / 9 / 10 / 10 / 10 / 10 |
| Moons per planet (each planet) | 0.68 / 0 / 2 / 3 / 5 / 7 / 8 | 0.82 / 0 / 2 / 4 / 6 / 8 / 8 | 0.90 / 0 / 3 / 4 / 7 / 8 / 8 |
| Most moons on one planet | 1.26 / 1 / 3 / 4 / 6 / 8 / 8 | 1.96 / 1 / 5 / 6 / 7 / 8 / 8 | 2.15 / 1 / 6 / 6 / 8 / 8 / 8 |
| Moons per system | 1.73 / 1 / 5 / 7 / 13 / 19 / 28 | 3.91 / 2 / 11 / 14 / 19 / 23 / 30 | 4.34 / 2 / 13 / 15 / 20 / 24 / 30 |
| **Total bodies** | 5.44 / 4 / 11 / 14 / 22 / 29 / 39 | 9.99 / 8 / 21 / 24 / 29 / 34 / 41 | 10.46 / 8 / 22 / 25 / 30 / 34 / 41 |
| Non-star bodies | 4.27 / 3 / 10 / 13 / 21 / 28 / 38 | 8.69 / 7 / 19 / 23 / 28 / 33 / 40 | 9.16 / 7 / 21 / 24 / 29 / 33 / 40 |
| Solid bodies (planets + moons) | 3.38 / 2 / 8 / 11 / 17 / 24 / 32 | 6.95 / 5 / 16 / 19 / 23 / 28 / 35 | 7.32 / 5 / 17 / 20 / 24 / 28 / 36 |
| Giant planets | 0.88 / 1 / 2 / 3 / 5 / 6 / 9 | 1.74 / 1 / 4 / 5 / 6 / 8 / 10 | 1.84 / 1 / 4 / 5 / 6 / 8 / 9 |
| Solid planets (incl. ocean) | 1.65 / 1 / 4 / 5 / 6 / 8 / 10 | 3.04 / 3 / 6 / 6 / 8 / 9 / 10 | 2.98 / 3 / 5 / 6 / 7 / 9 / 10 |
| Most moons on a giant | 1.55 / 1 / 4 / 5 / 7 / 8 / 8 | 2.19 / 1 / 5 / 6 / 8 / 8 / 8 | 2.44 / 2 / 6 / 7 / 8 / 8 / 8 |
| Most moons on a solid planet | max 2 | max 2 | max 2 |

The home ring matches "all stars" closely: total bodies p99 20, max 36.

The mapper still drops bodies for non-pool reasons even with unlimited limits. This is about 9 % of generated moons (1.91 → 1.73
per system) and no planets:
- 46 451 moons: "Sphere of influence is smaller than the body and its atmosphere".
- 5 697 moons: orbit does not fit inside the parent's SOI.
- 15 750 companions: outside the ProxyStar SOI.

That is a mapper and generator issue for P3, not a pool issue.

### 2.2 Per BodyKind, per system

Mean / p95 / p99 / max per system.

| Kind | All stars | F/G/K |
|---|---|---|
| Lava | 0.02 / 0 / 1 / 4 | 0.15 / 1 / 2 / 4 |
| Rocky | 1.12 / 4 / 5 / 8 | 2.55 / 5 / 6 / 9 |
| Ocean | 0.03 / 0 / 1 / 2 | 0.04 / 0 / 1 / 2 |
| Ice | 0.48 / 2 / 3 / 6 | 0.30 / 2 / 3 / 8 |
| MiniNeptune | 0.51 / 2 / 3 / 7 | 1.20 / 3 / 4 / 9 |
| IceGiant | 0.25 / 1 / 2 / 6 | 0.20 / 1 / 3 / 6 |
| GasGiant | 0.11 / 1 / 2 / 4 | 0.33 / 2 / 3 / 4 |
| HotJupiter | 0.01 / 0 / 1 / 1 | 0.01 / 0 / 0 / 1 |
| Moon | 0.96 / 4 / 7 / 15 | 2.41 / 7 / 9 / 19 |
| IcyMoon | 0.77 / 4 / 8 / 19 | 1.50 / 8 / 12 / 21 |

### 2.3 Surface flags per kind

All mapped bodies, population-weighted sample.

| Kind | Bodies | Role | Atmosphere | Ocean | Solid surface | Oxygen |
|---|---|---|---|---|---|---|
| Lava | 7 319 | planet only | 0 % | 0 % | 100 % | 0 % |
| Rocky | 336 628 | planet only | 36.6 % | 0 % | 100 % | 0 % |
| Ocean | 8 794 | planet only | 100 % | 100 % | 100 % | 8.0 % |
| Ice | 142 619 | planet only | 95.8 % | 0 % | 100 % | 0 % |
| MiniNeptune | 152 748 | planet only | 100 % | 0 % | 0 % | 0 % |
| IceGiant | 75 414 | planet only | 100 % | 0 % | 0 % | 0 % |
| GasGiant | 33 627 | planet only | 100 % | 0 % | 0 % | 0 % |
| HotJupiter | 3 654 | planet only | 100 % | 0 % | 0 % | 0 % |
| Moon | 288 447 | moon only | 9.2 % | 0 % | 100 % | 0 % |
| IcyMoon | 231 185 | moon only | 20.9 % | 0 % | 100 % | 0 % |

So moons are always solid, never ocean, never giant. Ocean worlds are the only bodies with an ocean, always have an atmosphere,
and appear in 3–4 % of systems (at most 2 per system).

## 3. Archetypes (hypothesis; the template research may regroup)

| Archetype | Kinds it shows | Template (hypothesis) | Can also show | Per-system need, F/G/K (mean / p95 / p99 / max) |
|---|---|---|---|---|
| Star (ProxyStar) | primary star | Sun clone (as today) | – | 1 |
| Companion | orbiting companion | Sun clone, orbits the ProxyStar | – | 0.30 / 1 / 1 / 1 |
| Giant | GasGiant, HotJupiter, IceGiant, MiniNeptune | Jool clone (no PQS, gas-giant scaled shader) | nothing else | 1.74 / 5 / 6 / 10 |
| Solid (atmosphere-capable) | Rocky, Lava, Ice, Moon, IcyMoon, with or without atmosphere | Duna clone (PQS + AFG, no ocean; today's planet slot) | airless bodies with the AFG off (the reskinner toggles `b.atmosphere` and the AFG GameObject today); the scaled rim shader may need adjusting | 6.91 / 19 / 23 / 35 |
| Ocean | Ocean | Laythe or Eve clone (ocean PQS + AFG); not Kerbin, which carries KSC | other solids only if the ocean PQS can be switched off: UNVERIFIED, and removal is destructive (research 01 §7.18) | 0.04 / 0 / 1 / 2 |
| *(optional split)* Airless / IcyAirless | the solid kinds without an atmosphere | Ike/Mun and Vall/Eeloo | each other, if only textures differ | Airless 4.50 / 10 / 12 / 19; IcyAirless 1.25 / 7 / 10 / 20 |

Atmosphere-capable split: SolidAtm bodies per F/G/K system are 1.16 / 5 / 8 / 17 (planets 0.75 / 3 / 4 / 8, moons
0.41 / 3 / 7 / 15).

## 4. Layout families and coverage

"Fit" means every mapped body gets a slot. Misfits drop bodies: moons first, and planets only if a planet class overflows.
Coverage = % of systems that fit fully.

| Family | Rule | Slots | All stars | F/G/K | F/G/K inner | Home ring |
|---|---|---|---|---|---|---|
| **V2 (proposed)** | planet slots (giant / solid / ocean), then moon slots; moons re-parent to any planet slot | **40** = 1+1 + 8 giant + 8 solid + 2 ocean + 20 moon | **99.90 %** | **99.26 %** | 99.16 % | 99.91 % |
| V2 lean (≈ p95) | same | 34 = 1+1 + 6+8+2 + 16 | 99.58 % | 97.02 % | 95.99 % | 99.77 % |
| V2 mid | same | 37 = 1+1 + 7+8+2 + 18 | 99.82 % | 98.54 % | 98.08 % | 99.88 % |
| V2 full | same | 46 = 1+1 + 8+10+2 + 24 | 99.99 % | 99.94 % | 99.91 % | 100.00 % |
| V2 max | same | 52 = 1+1 + 10+10+2 + 28 | 100 % | 100.00 % | 100.00 % | 100 % |
| V1 role-agnostic | any solid slot is a planet or a moon | 36 = 1+1 + 8 giant + 24 solid + 2 ocean | 99.93 % | 99.47 % | 99.19 % | 99.97 % |
| V1 lean | same | 31 = 1+1 + 7+20+2 | 99.63 % | 97.15 % | 95.96 % | 99.80 % |
| V1 | same | 42 = 1+1 + 10+28+2 | 99.99 % | 99.95 % | 99.93 % | 100.00 % |
| V3 fixed parents (today's `SkinApplier`) | each planet slot owns moon slots; giant caps 8,6,4,3,2,2; solid caps 2,2,2,1,1,1,1,1,0,0 | 54 | 99.86 % | 98.94 % | 98.45 % | 99.94 % |
| V3 | giant caps 8,8,6,5,4,3; solid caps 2 ×10 | 72 | 99.92 % | 99.39 % | 99.17 % | 99.96 % |
| Strict 5 archetypes (no AFG toggle) | best split for 40 non-star slots, giant / atm / ocean / airless / icy 7/9/1/13/10 | 42 | – | 98.31 % | – | – |
| Strict 5 archetypes | best split for 44 slots, 7/10/1/14/12 | 46 | – | 99.24 % | – | – |

What misfits lose (V1 36 / V2 40):
- Mean bodies dropped per F/G/K system: 0.012 / 0.014.
- Among V1-36 misfits, p99 drops are 7 bodies and the maximum is 11–12 (not measured for V2).
- Systems that lose a planet: ≤ 0.02 % (more than 8 giants).
- An ocean world falling back into a solid slot without its ocean: < 0.03 % of systems at 1 ocean slot, 0 % at 2.

Why V2 over V1, although V1 is 4 slots smaller:
- In V2 every moon slot has a higher index than every planet slot. Stock lists sorted by `flightGlobalsIndex`, and
  `BodyReskinner`'s `InsertByIndex` into `Planetarium.Orbits` (an M1-VERIFY note), then update parents before children.
- In V1 a moon can sit below its parent's index. It would need an explicit depth-first re-sort, or risk a one-frame parent lag
  (a planet at 10 km/s moves 200 m per 0.02 s frame).
- If the depth sort is cheap and verified, V1 at 36 is the better deal.

Proposed V2 slot order. It is append-only after v1: slots 0 and 1 are unchanged.

| Slot | Count | Archetype | Template | Parent |
|---|---|---|---|---|
| 0 | 1 | ProxyStar | Sun | Kerbol (as v1) |
| 1 | 1 | Solid planet | Duna | slot 0 (as v1) |
| 2 | 1 | Companion star | Sun | slot 0 |
| 3–9 | 7 | Solid planet | Duna | slot 0 |
| 10–11 | 2 | Ocean planet | Laythe/Eve | slot 0 |
| 12–19 | 8 | Giant planet | Jool | slot 0 |
| 20–39 | 20 | Moon | Duna (or Ike + AFG, if templates allow) | placeholder parent; re-parented at re-skin |

Code consequences:
- **`PoolLimits`** must become per archetype: giant planets 8, solid planets 8 (ocean overflow falls back to solid), ocean 2,
  moons 20, companion 1. `MaxMoonsPerPlanet` 8 only mirrors the generator cap; it is no pool constraint once moons re-parent.
- **Mapper drop policy.** Today the mapper drops every moon of the later planets once `MaxMoons` is reached. Dropping the
  smallest moons system-wide would keep moons on every planet.
- **`SkinApplier`** must match slots by archetype and stop requiring `d.ParentSlot == parentSlot` for moons.
  `BodyReskinner.ResolveParent` already re-parents across slots (with a warning). Re-parenting a live body (`orbitingBodies`,
  orbit renderer, map hierarchy) needs one in-game check.

## 5. Cost

| Item | Measured (M1) | Estimate for the 40-slot pool | How to measure in game |
|---|---|---|---|
| Prefab clone per slot | 0.5–3.3 ms per slot (task brief, from M1 per-slot log lines); 5.8 ms injection for 2 slots | 20–130 ms | `Pool: injected N slot(s) ... in X ms` |
| `OnPSystemReady` fix-up | 9.9 ms for 2 slots | ~80–200 ms (per-slot part only; includes baseline and park) | `Pool: OnPSystemReady done in X ms` |
| Stock spawn of the clones | stock PSystemSpawn → OnPSystemReady 360–510 ms for 19 bodies (17 stock + 2 slots) | unknown: 0.7–1.0 s if each clone cost an average stock body; probably much less, since parked clones have inactive PQS (01 §6) | `OnPSystemReady N ms after PSystemSpawn Awake` at pool size 2 vs 40; KSPCF "Planetary system loaded in" |
| **Startup total** | – | +0.3–1.3 s (estimate) | the three lines above, with a dev switch that truncates the layout |
| Re-skin, solid slot | RebuildSphere 3.3–8.2 ms; scaled mesh 122 ms (267 ms first in session) for 16 131 vertices; 2-slot system 130–280 ms | ~125–135 ms per solid body | `Pool: M1 cost ...` lines per slot |
| Re-skin, star or giant | – (code path: no PQS, so only the transform scale changes) | a few ms | same |
| **Re-skin per F/G/K system** (main thread, in the Tracking Station) | – | p50 5 solids ≈ 0.65 s; p90 16 ≈ 2.1 s; p99 23 ≈ 3.0 s; max 35 ≈ 4.5 s (+0.15 s first time). All stars p50 ≈ 0.26 s | swap log per step, for a p99 system |
| Memory, parked slot | not measured; 20 swaps grew Unity native by only +0.5 MB, the same as stock | 0.1–0.5 MB each (GameObjects, PQSMod components; meshes, MapSO and textures shared with the template), so 4–20 MB for 40 slots. Uncertain by about 10× | Mono heap + Unity native after GC at the main menu, pool 2 vs 40 (the bridge `/status` route already reports memory) |
| Memory, generated scaled mesh | 16 131 vertices measured | 48 B/vertex ≈ 0.77 MB + indices ≈ 0.2 MB ≈ 1 MB; ~2 MB with the CPU copy. **Park does not free it** (`GeneratedMesh` is destroyed only on the next Apply), so up to 28 solid slots × 2 MB ≈ 56 MB stay held | native memory before and after materializing the largest system |
| Memory, P3 textures (not built yet) | – | colour + normal map per body: 1024×512 RGBA32 with mips ≈ 5.3 MiB; 2048×1024 ≈ 21 MiB. A p99 F/G/K system (≈ 29 bodies) needs ~155 MiB at 1k or ~620 MiB at 2k; DXT compression cuts that 4–8× | same, plus 20 swaps between two large systems (leak check) |
| Per frame | hidden slots are inactive (no CBUpdate) | shown bodies = 17 stock + up to ~29 (p99) ≈ 46; research 04 warns about orbit lines and DOE above 30–40 | map-view and flight frame time with the largest system shown |

Recommendations from the cost:
- **Move scaled-mesh height evaluation off the main thread.** This is P3's pure-math PQSMod in Core plus jobs. Without it, a p99
  swap adds about 3 s of main-thread time.
- **Free generated meshes on Park.** Restore the template's scaled mesh and destroy the generated one.
- **Textures:** keep one shared placeholder texture for parked slots, use 1k textures by default, and give full resolution only
  to the focus body.

## 6. Save compatibility

What happens today to an M1/M2 save (`poolVersion = 1`) under a build with `PoolLayout.Version = 2`:
1. `GalaxyScenario.OnLoad` logs an error. `PoolCompatible` is false, so the pool is not re-skinned, `VbidStamping.DiscardPending`
   runs, and Reconcile is skipped. `SwapTransaction` refuses to travel. `OnSave` writes `poolVersion = 1` back, so the save stays
   stuck.
2. **Hazard.** Vessels in the foreign system were already resolved at ProtoVessel construction: no slot shows their VBID, so they
   fall back to their saved slot (`PG_SLOT`) and get that slot's v2 index. They end up orbiting a **hidden** v2 slot, a state the
   code calls impossible. Parked vessels (`PARKED`, no REF) are safe: they are layout-independent.
3. A v2 save loaded by an older build has REFs beyond its body count. This fails like removing the mod (Open problem 2) and
   cannot be fixed retroactively.

Proposal:
- **(a) Prefix compatibility, the main path.** Keep v1's slots 0 (ProxyStar, Sun clone, parent Kerbol, same distance and SOI)
  and 1 (planet, Duna clone, parent slot 0) unchanged as v2's first two slots.
  - Replace `PoolCompatible => saved == Version` with "the saved layout is a prefix of this one" (a small table in
    `PoolLayout`).
  - A v1 save then loads as-is: its `MATERIALIZED` (slots 0 and 1) re-applies, Reconcile runs, and `SavePoolVersion` becomes 2 on
    the next save.
  - The system shows only its M1 subset until it is re-materialized in place (an A→A swap: park by VBID, re-skin, restore).
    Bodies already in `MATERIALIZED` should keep their stored spec, so vessels re-home onto identical bodies.
- **(b) Generic migration, the safety net for any non-prefix change.** In the incompatible branch of
  `GalaxyScenario.LoadPoolState`, do not discard the pending checks:
  - Park every pending pool vessel by its stamped VBID with `VesselParking.Park(pv, scenario, c.Body)`. This is the call
    Reconcile already uses during OnLoad, before Vessel objects exist, and it was exercised in M1 §5.
  - Drop `MATERIALIZED`/`SLOTMAP`, keep the system id, and re-materialize it with restore on the next Tracking Station visit.
    Set `SavePoolVersion` to the current version.
  - Vessels with no usable `PG_BODY` (saves from before the Bug 3 fix) go to a "lost" bucket with a message. They are never left
    on an index.
- **(c) Refusal**, only for saves newer than the build (downgrade). Show a dialog and stop loading pool state.
- No public release exists (Version 0.0.1, no tags), so v1 saves are test saves (`pgtest`, `pgtest2`). (a) costs nothing because
  slots 0 and 1 already match V2. (b) is a small change and protects later layout bumps, which P3's template work will likely
  cause.

## 7. Open points

- Can one Duna-type template show airless bodies convincingly (AFG off, scaled rim shader)? If not, see the strict split in §4
  (+6 slots).
- Can the ocean PQS be switched off (non-ocean bodies in ocean slots)? It only adds about 0.3 % coverage, so it is not needed.
- Re-parenting a live body across slots, and the `Planetarium.Orbits` order (V1 only).
- The companion slot needs M2 lighting to handle a second star body; `SkinApplier` drops companions today.
- The mapper drops about 9 % of generated moons for SOI reasons. Worth a look in the P3 generator and mapper work.

---

## 8. Re-run after P3 step 2 (2026-11-30)

`tools/research/PoolStats/run-100k-p3-step2.txt`, mapper version 2 (`KspMapper(appearance: false)`; surfaces do not
change which bodies fit).

- **Layout v2 coverage is unchanged:** 40 slots (8 giant + 8 solid + 2 ocean planets, 20 moons) fit 99.26 % of F/G/K
  systems and 99.90 % of all systems. The layout was frozen at 40 slots in P3 step 3.
- **Companions:**
  - Companions shown as bodies fell from 17.6 % to 6.1 % of systems.
  - The others become background stars, because their SOI would reach their own star (34 651 cases) or a planet's.
  - Planets are mapped first and win over the companion, so no planet is dropped for a companion.
- **Moons:** about 46 000 are still dropped because their SOI is smaller than the moon plus 10 km of clearance. These
  are moonlets deep in a giant's gravity, clamped up to the 10 km minimum radius. Removing atmospheres rescued only a
  few dozen.
