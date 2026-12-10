# Multi-galaxy plan: other galaxies at real scale in one save

> **Status (2026-12-09): accepted by the owner ("recs fine": MQ1-MQ13 as recommended, decisions MG as proposed).** Nothing here is built, and nothing should be until the
> flying plan's steps 4–6 are merged (see "Order"). Written from research 31 (`docs/research/31-multiple-galaxies.md`),
> research 10, 19, 26, 29 and 30, `docs/flying-plan.md`, `docs/deep-sky-plan.md`, `docs/surface-features-plan.md` and
> the code on `main` (982bd57). Nothing was run in game. Anything not confirmed in code or in game is marked UNVERIFIED.
> Self-reviewed in three passes; what review did not settle is listed under "Review notes" at the end.
>
> Owner (2026-12-09), asked whether it is too soon for a real-scale universe with several galaxies: too soon to build,
> the right time to plan; "start the multi-galaxy plan".

Today a save holds one galaxy, generated from its seed, with Kerbol 26,900 ly from its centre. Every star's address
already carries that seed (`G<seed>/S<x.y.z>/<star>`), and the code refuses any address with another seed ("That star
belongs to another galaxy", `Core/Travel/TripKind.cs:72, 213`). Since the flying plan's real-scale work, stars sit at
their real light-year distances around a root that follows the player (`Pool/OriginRoot.cs`, FD16–FD24), so KSP only
ever sees the system the player is in, exact to millimetres, however far it is from home.

This plan adds the galaxies around the home galaxy: first its satellites (two Magellanic-like clouds and a few dozen
dwarfs within about 1e6 ly), then the rest of a Local Group (a large spiral neighbour about 2.5 Mly away, a smaller
spiral, compact and dwarf ellipticals, isolated dwarfs). Each galaxy has its own seed, type, stars, populations, central
black hole, sky and map look. The home galaxy does not change by one star.

**Exit, stage A** (step 8):
- the home galaxy, every golden section and every existing save unchanged (golden check byte-identical, `GeneratorVersion`
  still 1);
- the Magellanic-like clouds and the home galaxy's dwarfs in the sky, on the galaxy map and in the navigator;
- a ship reaching a system in another galaxy (Jump across galaxies until wormholes exist), flying there, landing, saving,
  reloading from the main menu, and coming home with every vessel where it was;
- the Tracking Station, favourites, search, records and the vessel ledger across galaxies;
- an old save migrated (it gains the neighbours, nothing else changes);
- no exceptions; the flying plan's and P4's exit tests still pass.

**Exit, stage B** (step 9): the same for the large spiral neighbour, its satellites and the ellipticals.

## Words used
- **Universe:** every galaxy of a save. Its seed is the save's seed.
- **Catalogue:** the list of galaxies a universe holds, generated from the seed (research 31 §1, §4).
- **Member:** one galaxy of the catalogue, by index: 0 is home, 1 to N the others.
- **Galaxy seed:** the 64-bit seed of one member. Home's is the save's seed; the others' are derived from it (MG3).
- **Galaxy ID:** `G<galaxy seed, 16 hex>`, the first part of every VBID in that galaxy.
- **Universe frame:** home's galactic frame, centred on home's galactic centre (MG6).
- **Galaxy model:** the shape, density and population rules of one galaxy type (MG7, MG8).
- **Host:** the large galaxy a dwarf orbits (home for the Magellanic-like clouds).
- **Stage A, B, C:** the satellites; the rest of the Local Group; a later, separate Local Volume (MG1).

## What the player sees
**At home.**
- On a dark sky, two grey patches well away from the band: a large one about 10° across and a smaller one 20° from it,
  as bright as the Magellanic Clouds (magnitudes about 0.1 and 2.3). Elsewhere, a faint spindle about 3° long, the large
  spiral neighbour, at the edge of what the eye sees (magnitude about 3.4), and fainter still a small spiral. Dwarf
  spheroidals are invisible to the eye, as the real ones are. All of it in the eye look's grey (deep-sky DS1); the
  photo look gives the colours.
- The galaxy map zooms out past the whole galaxy: the home galaxy becomes a lit disc among a scatter of small galaxies,
  each labelled with its name and type. Zooming into another galaxy resolves its stars.
- The navigator's Galaxy tab has a galaxy picker and a list of galaxies (type, distance, size, stars, visited). Search
  takes star addresses and galaxy IDs from any galaxy.

**Getting there.**
- Through intergalactic wormholes, when the flying plan builds wormholes: each galaxy has at least one pair to its host
  or its nearest large galaxy, and home's mouths lie a drive trip from home (MQ7).
- Until then, Jump reaches another galaxy like any star (a setting, on by default: MQ6). It costs a jump day.
- Drives can fly anywhere, but the numbers rule them out between galaxies: the nearest cloud is 160,000 ly away, 5,300
  years at 30 c (1.7e11 s of game time, 19 real days at full warp); the large neighbour is 83,000 years at 30 c, past
  the clock's 1e12 s limit (research 31 §8.1).
- Cruise refuses with the reason (centuries become millions of years).

**In another galaxy.**
- **A Magellanic-like cloud:** the home galaxy spans about 34° by 19°, nearly two hand-spans at arm's length: a tilted
  disc with arms, a bright bulge and dark lanes. The stars around are younger and poorer in metals, so fewer gas giants;
  star-forming knots nearby.
- **A dwarf spheroidal:** stars far apart (5–8 ly to the nearest), all old, red and poor in metals; no nebulae; the
  host galaxy 7–30° across, by distance.
- **The large spiral neighbour (stage B):** its own band and bulge, its own seeded arm and core names, and a central
  black hole of about 1e8 M☉ with a star circling it. The home galaxy is a 2° spiral in its sky.
- **A compact elliptical (stage B):** a dense, uniform swarm of old stars, the sky bright with them.
- Everything else works as at home: loading, flying, landing, saving, the Tracking Station, records.

**Records.** World firsts per system as today (any galaxy); a "Galaxies visited" list (first arrival, vessel).

## Where it starts
- **Identity:** VBIDs carry a 64-bit seed (`Core/Model/Vbid.cs:20, 58-74`). A sector's hash starts from
  `SplitMix64.Mix(seed ^ GeneratorVersion.Current)` (`Core/Generation/SectorGenerator.cs:120-126`), so a different seed
  is a different, independent galaxy with the same code. Sector coordinates are `long` (`Core/Model/SectorCoord.cs:14-16`).
- **One galaxy everywhere:** `GalaxyParameters` describes one exponential disc with log-spiral arms
  (`Core/Generation/GalaxyParameters.cs:34-47`), whose bulge is only a region name. About 12 plugin sites build their
  own `SectorGenerator(seed, new GalaxyParameters(densityPerMille))` (`UI/GalaxyContext.cs:54-60`,
  `Pool/OriginRoot.cs:75-111`, `GalaxyMap/MapWorker.cs`, `Rendering/SkyRenderer.cs`, `Rendering/SkyData.cs`,
  `Swap/TripCheck.cs`, `Swap/SoiGate.cs`, `Swap/TravelTransaction.cs`, `Swap/ManeuverHelpers.cs`, three dev probes).
- **Other seeds are refused** in six places: `TripKind.cs:213`, `Navigation.cs:51`, `UI/DetailPane.cs:192-194`,
  `Browse/JumpTarget.cs:55` with `UI/Panels/GalaxyPanel.cs:504-507`, `Browse/FavoritesView.cs:147-151` (counted as
  hidden, kept in the save) and `Systems/GalaxyObjects.cs:40` (`Unknown`).
- **Special systems** go through one resolver (`Systems/GalaxyObjects.cs`, deep-sky DS9): home (`Sky/HomeSystem.cs`,
  star index `int.MaxValue` in sector (420, 0, 0)) and the galactic centre (`Systems/GalacticCentre.cs`, index
  `int.MaxValue − 1` in sector (0, 0, 0), fixed 4.15e6 M☉, SOI 5e13 m, S2). Neither check reads the seed
  (`HomeSystem.cs:24`, `GalacticCentre.cs:59`); 49 home checks in 23 files rely on a seed check made before them.
- **Populations:** `SystemGenerator.cs:37-44` draws a star's age (0.1–10 Gyr, 8–12 Gyr above 2,000 ly) and [Fe/H]
  (−0.06 dex/kpc around 8.2 kpc, σ 0.2), both for the Milky Way only. `StarEstimate.EvolvedFrom`
  (`Core/MapData/StarEstimate.cs:69-78`) repeats the same draws for the map and sky.
- **Real scale:** `Core/Flight/GalaxyLayout.cs` puts stars about the root from an anchor (a star, or a base position
  plus metres), sector-first, in home's frame; `OriginRoot` moves the root before any scene that takes the player to
  another system (R2) and keeps gap ships exact (`LAYOUT/GAP`). Tested to 8.2e20 m (flying plan step 2).
- **One sky frame** (FD10): `SkyFrame.ForSystem` returns home's frame for every system (`Core/Sky/SkyFrame.cs:84-88`).
- **The sky** bakes the viewer's galaxy from `FarSkyModel` (a disc, separable in height, dust from home's radius;
  `Core/Sky/FarSkyModel.cs:42-59`) into a 2048² cubemap per view, on a worker.
- **The map**: view widths 5e-11 to 200,000 ly (`Core/Map/GalaxyMapCamera.cs:34-35`); the volumetric galaxy
  (`Core/Map/GalaxyVolume.cs`, shader `PGMapVolume`) ray-marches one galaxy from galactocentric uniforms
  (`PGMapVolume.shader:68-80`, `GalaxyMap/GalaxyMapScene.cs:420-448`). `GalaxyVolumeRenderer.Trace` is its CPU
  reference and gives linear light along any ray from any point.
- **Saves:** `GalaxyScenario` (`src/ProceduralGalaxies/GalaxyScenario.cs:510-528`) writes `seed`, `densityPerMille`,
  `generatorVersion`, `poolVersion`, edits, pool groups, parked systems and the layout. Everything that names a place
  names it by VBID, so it already carries the galaxy.
- **Time:** trips refuse plans past 1e12 s of UT (`Core/Travel/TravelSettings.cs:32`; research 26).

## Decisions (accepted 2026-12-09)
1. **MG1. A staged path to a Local Group** (research 31 §2, MQ1).
   - **Stage A:** the home galaxy's satellites within about 1e6 ly: a Magellanic-like pair (a barred irregular and a
     small irregular) and dwarf spheroidals.
   - **Stage B:** the rest of a Local Group within about 5e6 ly of home: a large spiral neighbour at about 2.5 Mly with
     its satellites, a small spiral, a compact and a dwarf elliptical, isolated dwarf irregulars.
   - **Stage C, later and in its own plan:** a finite Local Volume of nearby groups (giant ellipticals, lenticulars) to
     about 3e7 ly, if wanted.
   - **Not planned:** an endless procedural universe. It is reachable by design (MG3, MG4) but gives little: no one
     reaches a second group within the clock's limit, and the cost is all map and sky.
   - The catalogue holds every stage A and B member from step 1, so stage B adds galaxy models, not catalogue changes.
2. **MG2. The home galaxy never changes.** Same seed, same `GalaxyParameters` defaults, same `SectorGenerator` disc
   path, same `SystemGenerator` population lines, same region names, deep-sky objects, black hole and S2.
   `GeneratorVersion.Current` stays 1. Every existing golden section stays byte-identical; CI fails otherwise. New code
   runs only for galaxies whose model is not the home disc.
3. **MG3. One universe per save, seeded by the save's seed.** Member k's seed is
   `AddressHash.Of(universeSeed, UniverseStream, k)` with a tagged base ("UNIVRS", like `RegionMap`'s "REGION",
   `RegionMap.cs:15`); member 0 (home) keeps the save's seed itself. A derived seed equal to another member's is drawn
   again (a 2^-64 chance per pair, tested anyway).
4. **MG4. VBIDs keep their grammar; a galaxy's ID is its seed.** A star of member k is `G<seed_k>/S<x.y.z>/<i>`.
   The catalogue builds a seed → member map at load (about 100 entries), so any VBID resolves to its galaxy. A galaxy's
   own ID is `G<seed_k>` (a new `GalaxyId` type, parsed exactly like a VBID's first part). Catalogue names of stars gain
   a galaxy code ("PG 12.-3.0-42" stays home's; another galaxy's star reads "PG7 12.-3.0-42"; taste, MQ4).
5. **MG5. A seeded Local Group template** (catalogue version 1; research 31 §1.4). Fixed roles in a fixed order (home,
   the two clouds, home's dwarfs, the large spiral, its compact and dwarf ellipticals and dwarfs, the small spiral,
   isolated dwarfs); each role's distance, direction, size, mass, shape and orientation drawn from the member's own hash
   within real ranges; directions random per seed. Not the real Local Group's positions or names.
   - **Members never overlap:** every member's extent (the radius beyond which its model gives no stars) stays clear of
     every other's with a margin, so a place belongs to at most one galaxy and star queries, the approach guard and
     FD20 stay single-galaxy. The compact elliptical sits beyond the large spiral's disc (25–40 kpc, not M32's 6.5).
6. **MG6. The universe frame and positions** (research 31 §5).
   - The universe frame is home's galactic frame. A member's centre is stored as whole light-years (`long` × 3), its
     orientation as fixed-point angles turned into a `SkyRotation` with `DetMath`.
   - A place is (member, `GalaxyPosition` in that member's own sector grid). The grid extends past the galaxy, so a ship
     between galaxies has a place too.
   - Offsets: within one galaxy, sector-first as today (exact to the double step of the offset itself); between galaxies,
     the whole-light-year centre offset plus the rotated galactocentric parts, summed in doubles (at most about 2e7 m of
     rounding at 1e7 ly, for bodies nobody is near).
   - `HomeSystem.IsHome` becomes seed-aware (it compares only index and sector today, `Core/Sky/HomeSystem.cs:24`, and
     49 calls rely on an earlier seed check): only member 0's reserved VBID is home. `GalacticCentre.IsCentre` stays
     seed-free on purpose: every member has its own centre.
   - `SkyFrame.ForSystem(star)` returns the member's rotation followed by home's frame, so FD10 holds across galaxies:
     every loaded star's body lies where every sky draws it.
7. **MG7. One model interface for galaxy shapes** (research 31 §3.3, §3.6).
   - Models: the home disc (today's code, untouched); a disc with a classical or pseudo-bulge and an optional bar (other
     spirals); a spheroid (ellipticals, dwarf ellipticals, dwarf spheroidals); a clumpy irregular (with an optional
     off-centre bar for the Magellanic-like cloud).
   - `SectorGenerator` keeps its star path (count jitter, per-star hashes, IMF, positions) and asks the model only for
     `ExpectedStarCountQ16`. Profiles are computed with `DetMath` and quantised to Q16 before they touch the integer
     count, as the spiral arms are today (`SectorGenerator.cs:57-59`).
   - Sector size per galaxy: 64 ly for discs, 16–32 ly for compact or small galaxies, so no sector passes
     `MaxStarsPerSector` and the density is sampled finely enough.
   - A core density cap (MQ9) of 1 star per cubic light-year, ten times the home centre's.
8. **MG8. Populations per type by remapping the existing draws** (research 31 §3.4).
   - `SystemGenerator` keeps every draw in its order. The age's one uniform and the metallicity's Irwin–Hall normal
     become inputs to the galaxy's `StellarPopulation`, which maps them to its own age distribution and [Fe/H] mean,
     gradient and spread. Another galaxy's branch consumes exactly one uniform for the age and twelve for [Fe/H].
     Home's population is today's two lines, word for word.
   - The same hook goes into `StarEstimate.EvolvedFrom` (`Core/MapData/StarEstimate.cs:69-78`), which repeats those
     draws for the map, the sky and deep-sky remnants; otherwise a dwarf's stars would show young and blue and load old
     and red. A Core test holds the two copies equal per population.
   - No new draw anywhere in `SystemGenerator` (research 30 §3.1 rule 1 says the same for surfaces).
9. **MG9. A central black hole per galaxy where one belongs** (research 31 §3.5, MQ10).
   - The centre's VBID form already works per seed (`GalacticCentre.Id(seed)`, `IsCentre` by index and sector).
   - Home keeps 4.15e6 M☉ and S2 (C1, C4). Others: the Kormendy & Ho relation on the bulge mass for ellipticals and
     classical bulges; none for bulgeless discs (M33 has none above about 1,500 M☉) and for dwarfs without evidence of one.
   - SOI 5e13 m × √(M / 4.15e6 M☉), so the edge keeps C2's gentle 2 mm/s² (2.9e14 m for 1.4e8 M☉).
   - One seeded S-star for light (DS12), its orbit scaled to the mass. Mapped through `GalaxyObjects.PoolFor` as DS11:
     no `KspMapper.Version` bump.
10. **MG10. Versions and pins.**
    - `GeneratorVersion` never changes. A new `Universe.Version` covers the catalogue and every non-home model; saves
      store it (`universeVersion`).
    - A model is frozen once it ships to `main`. A later fix keeps the old path behind the version, the way
      `SurfaceGenerator.Version` keeps old surfaces, and a save keeps the version its vessels were placed under.
    - The golden file gains a universe section and one section per galaxy type; the old sections never change.
11. **MG11. Saves.**
    - `GalaxyScenario` adds `universeVersion` and `otherGalaxies` (chosen when the save is created, on by default, then
      locked like the density, so no vessel is ever left in a galaxy that was switched off).
    - An old save (no `universeVersion`) gains the universe on its first load, with a one-time notice that offers the
      one chance to switch it off; nothing at home changes (MQ5).
    - No new KSP bodies and no `PoolLayout.Version` change: the universe is Core data. Wormhole bodies come from the
      flying plan (W1).
    - The layout's point anchor gains an optional galaxy seed (an 11-part line; the old 10-part line means home).
    - A save that has been in another galaxy is not supported by older builds (as with `PoolTable` v4).
12. **MG12. The root works across galaxies unchanged** (FD16–FD18). The anchor can lie in any galaxy; Kerbol and any
    loaded star of another galaxy sit at their real offsets (1.5e21 to 5e22 m). If probe M0.1 shows errors or cost
    there, they are held dormant (scaled renderers off and orbit lines hidden, as `Pool/DormantGroups.cs` does for an
    unseen group) while the player is in another galaxy.
13. **MG13. The sky** (research 31 §6).
    - The viewer's own galaxy is baked from its model, as the home disc is today.
    - Other galaxies are baked into the far tier as extended light: each one's volume traced with
      `GalaxyVolumeRenderer` (spirals) or an analytic profile (spheroids, irregulars), scaled to its luminosity, dimmed
      by the viewer's own galaxy's dust along the ray, through the eye look's colour rule.
    - No resolved stars of other galaxies in v1 (their brightest stars are magnitude 9 or fainter from home).
14. **MG14. One map, with a universe level** (research 31 §7).
    - The view widens to 2e7 ly (stage B). Above about three times the focused galaxy's diameter the map is a universe
      view: every galaxy as a marker with a label and a look.
    - Small on screen, a galaxy is an impostor (its face-on image or projected profile, turned by its orientation);
      large, it is ray-marched. At most three galaxies ray-marched per frame.
    - Resolved stars, clouds and sprites serve the focused galaxy only.
15. **MG15. Between galaxies by wormhole; Jump in the meantime** (research 31 §8, MQ6–MQ8).
    - When the flying plan builds wormholes (W1–W7), intergalactic pairs join every galaxy to its host or nearest large
      galaxy (guaranteed, like the centre's C6). Home's mouths lie 100–1,000 ly from home.
    - Until then, Jump crosses galaxies behind a setting (`allowIntergalacticJump`, on).
    - Cruise between galaxies is refused, with the reason.
    - Anomalies (W6) stay within one galaxy in v1.
    - Drives may fly anywhere; the approach guard and flight records work across galaxies; nothing more is built for them.
    - Every time cost between galaxies is a gameplay duration (a jump day), never light-travel time: light time to the
      large neighbour is 7.9e13 s, where the clock runs 17–56 % wrong (research 26).
16. **MG16. Records.** Progress per system as now (keyed by VBID, so per galaxy for free). A "Galaxies visited" list
    in `GalaxyScenario` (galaxy ID, first arrival UT, vessel). Contracts home only (O14), science universal (O11), crew
    XP as now (O13).
17. **MG17. UI** (research 31 §9). A galaxy picker in the Galaxy tab; a galaxy list; search and the jump box resolve any
    galaxy's VBIDs and galaxy IDs; favourites across galaxies; the Tracking Station grouped by galaxy when more than one
    holds vessels; galaxy names in the detail pane, the travel card and "Systems in KSP"; distances between galaxies in
    kly and Mly.
18. **MG18. A static universe.** No galaxy moves, rotates or merges; no light-travel delay, no redshift. A galaxy is
    where its seed put it, forever.

## Owner questions
Owner (2026-12-09): "recs fine": every question is answered as recommended.

| # | Question | Recommendation |
|---|---|---|
| MQ1 | Scope (MG1): satellites first (stage A), then the Local Group (B), a Local Volume (C) only if wanted later, no endless universe? | Yes. A gives the best views (the home galaxy from outside) for the least work; B adds the big spiral and the ellipticals; C and an endless universe add mostly map and sky that no ship can reach. |
| MQ2 | A seeded template with the real Local Group's roles (two clouds, a big spiral, a small spiral, ellipticals, dwarfs), or a freely random group? | Template, values seeded within real ranges, directions random. It looks like home's real neighbourhood and is easy to test. |
| MQ3 | How many dwarfs? Real counts (research 31 §1.2): 111 confirmed dwarfs within the group's 1.06 Mpc; the Milky Way has 57 confirmed satellites (14 brighter than M_V −8, the rest ultra-faint) and about 220 predicted; M31 has 39 known. | Home: the two clouds, 10 classical dwarf spheroidals and 20 ultra-faints. The large spiral: a compact and 3 dwarf ellipticals, 12 classical and 20 ultra-faints. The small spiral: 2. Isolated dwarf irregulars: 10. About 80 galaxies, real proportions at about two thirds of the known count. Ultra-faints hold 2,000 to 170,000 stars: tiny galaxies worth a visit. |
| MQ4 | Names. | Seeded proper names with a type word ("Varo Cloud", "Sefa Dwarf", "Imen Galaxy"); the home galaxy named after its core ("<core> Galaxy", the core name the black hole already uses). Star codes "PG" at home, "PG<k>" elsewhere. |
| MQ5 | Do old saves gain the neighbours on load? | Yes, with a one-time notice and the `otherGalaxies` setting to switch them off. Home does not change. |
| MQ6 | Can players reach other galaxies before wormholes exist? | Yes: Jump across galaxies, behind a setting that is on until wormholes ship, then follows Cruise's W7 setting. |
| MQ7 | Intergalactic wormholes: how many, and where? | One guaranteed pair per galaxy to its host or nearest large galaxy; home's mouths 100–1,000 ly from home, so the first step is a drive trip. More pairs, seeded and rare, between large galaxies. |
| MQ8 | The time an intergalactic transit costs. | A jump day, as W5. Light-travel times (160,000 to 2.5 million years) would break the clock. |
| MQ9 | Star density in other galaxies. | Real stellar masses at the home generator's ratio (1.74 stars per solar mass, so the large spiral holds about 2.4 times home's stars), the save's density setting applied, and a core cap of 1 star per cubic light-year (a real compact elliptical's core holds about 4.7). |
| MQ10 | Central black holes elsewhere. | By the bulge relation, with a seeded S-star for light; none in bulgeless discs and in dwarfs. |
| MQ11 | A career reward for reaching a new galaxy? | Record only in v1 ("Galaxies visited"); each system's World Firsts pay as usual. |
| MQ12 | Drives between galaxies. | Allowed, no extra help; the drive card warns when an arrival would pass 1e11 s of UT, a tenth of the clock's limit. |
| MQ13 | Ship the clouds in the home sky early (steps 1, 2a and 4 with only the plugin wiring the sky needs), before travel, the map and the UI? | Yes, as an optional early merge if the flying plan is still running when 2a is done. It is visible, needs no KSP loads of other galaxies, and freezes only the catalogue and the two cloud models, which stage A freezes anyway. |

## Steps
Each step ends with a commit and its own checks. Core work is tested with `dotnet test` and the golden check under
.NET and Mono. In-game work uses its own install copy (`Galaxy-1`, a copy of Almost-Stock), on copies of `pgtravel` and
`pgcareer` (`pgmg`, `pgmgcareer`), never the owner's saves; at most two KSPs at once counting the owner's; never built
into while KSP runs. Test output goes to `test-output/multi-galaxy/<step>-<date>/`.

### Step 0: probes and offline numbers
No product code; dev routes and throwaway tools only.
- **M0.1 Kerbol far away (in game, one KSP slot).** On `main`'s build plus a dev route variant of `/origin/move`
  taking a point anchor with a large sector (the code allows it today: `SectorCoord` is `long`). Anchor 1.5e21, 2.4e22
  and 1e24 m from Kerbol, with home vessels, L loaded in group 1 and a gap pair at the anchor:
  - exceptions and Unity warnings in `KSP.log` (an invalid bounding box, look rotation, NaN);
  - frame time against the same scene anchored at home;
  - the Tracking Station and map view, Space Center, VAB, F9 and a main-menu reload;
  - the root moved back home: home vessels' orbits, landers within 1 cm, the gap pair within 1 mm (as `fly2.py ladder`).
  Decides MG12's dormant rule. The 1e24 m case is for stage C: it crosses scaled space's float-square line (1.84e19
  scaled units, 1.1e23 m; research 31 §5.3), which stages A and B stay below.
- **M0.2 Catalogue numbers (offline).** A draft template for four seeds: members, distances, masses, star totals at
  100 % and 10 % density, sector counts, the densest sector, nearest-neighbour pairs failing FD20 in every core.
- **M0.3 Sky patches (offline).** `GalaxyVolumeRenderer` patches of the large spiral and the clouds seen from home, and
  of the home galaxy seen from a cloud, a dwarf spheroidal and the large spiral, composed into `--bench-farsky`
  panoramas; the bake time added.
- **M0.4 Model sheets (offline).** Face-on and edge-on column images of every galaxy type, for the owner's taste.
- **M0.5 Determinism.** The draft density models under .NET and Mono, bit-identical.
- **Owner decisions after step 0:** MQ1–MQ13 if still open; the type sheets (taste).

**Built:** M0.1's dev routes (`Dev/OriginProbe.cs`: `/origin/move-far`, `place-at-anchor`, `far`, `focus`, `f5`, `f9`)
and `tools/ingame/mg01.py`, on branch `mg-probe-m01`; M0.2–M0.5 not yet. **In game:** M0.1 run 2026-12-09, and
2026-12-10 on `main` with flying step 4 (below). R22 and R23 (STATUS) are the two problems it found; neither is fixed.

#### M0.1 in game (2026-12-09)
Fly-3, build of `main` at `dd24b74` (before flying step 4) plus the probe routes; save `pgm01` (a `pgfly` copy); output
`test-output/multi-galaxy-2026-12-09/m01/run2/` (`mg01.json`, `console.log`, `shots/`). Per case: the root moved so
Kerbol is D from it (the anchor lands on a whole 64 ly sector: 8.56e17 m for the asked 1e18), a ship and a 100 m pair
placed 5e12 m from the anchor, then flight (FD18 self-anchor), map view, stock F5/F9, Tracking Station focus, Space
Center, VAB, a main-menu reload, the root home, and the saves and re-flown readings against before. `home` ran first and
`home2` last; `d1e18` is a control inside the home galaxy.

| | home | 1e18 | 1.5e21 | 2.4e22 | 1e24 | home2 |
|---|---|---|---|---|---|---|
| Exceptions, NaN, invalid bounding box, Infinity | 0 | 0 | 0 | 0 | 0 | 0 |
| Errors (the known three: Blueshift scenario, null scenario module, screen position out of frustum) | 60 | 64 | 70 | 70 | 70 | 61 |
| Look rotation lines (4 per Tracking Station load after a flight) | 12 | 8 | 20 | 24 | 12 | 4 |
| Frame time p50, ms: flight / map / TS / SC / VAB | 4.1 / 21 / 22 / 4.5 / 15 | 3.6 / 20 / 9.4 / 4.5 / 12 | 3.7 / 13 / 9.6 / 4.4 / 16 | 3.4 / 14 / 8.9 / 4.0 / 15 | 7.2 / 21 / 9.0 / 4.0 / 26 | 3.6 / 22 / 23 / 12 / 29 |
| Flight, map, TS, SC, VAB, F9, menu reload | pass | pass | pass | pass | pass | pass |
| Saved orbits after the round trip (23 vessels, 7 elements) | exact | exact | exact | exact | **6 damaged** | exact |
| Saved landed places | exact | exact | exact | exact | exact | exact |
| L lander re-flown, height change | −0.25 cm | −0.32 cm | −0.27 cm | −0.78 cm | +0.28 cm | −0.05 cm |
| Gap pair near L (spacing; steady while flown) | 100.0012 m; 0.02 mm | 100.0009; 0.04 mm | 100.0083; 0.02 mm | 100.0056; 0.12 mm | 100.0108; 0.13 mm | 100.0099; 0.03 mm |
| Pair at the anchor: after flight start, then back home | 99.997, 100.000 m | 99.996, **0** m | **0.003 m, 227 km** | **0 m, 6,632 km** | **0.012 m, 4.85e8 m** | 100.004, 100.004 m |

- Drawing and scenes need nothing at these distances. Every scene passes, F9 keeps the point anchor exactly, the
  menu reload applies the saved point layout. At 1e24 m Kerbol's scaled position (1.67e20 units) has a float square
  past the float range, yet its renderers keep finite bounds and nothing is logged. Frame time is flat to 2.4e22 m; the
  1e24 m flight (7.2 ms against 3.4–4.1) was host noise: re-measured 2026-12-10, it is as fast as home (below). The
  home rover on the runway re-flies up to 3.5 cm off at home too: it settles on unpack (its saved place is exact).
- **R22: stock's SOI test in world coordinates.** With the root D away, a world position carries a step of
  2^(⌊log2 D⌋−52) m per axis: 65–262 km at 1.5e21, 1–4.2e6 m at 2.4e22, 3.4e7–1.3e8 m at 1e24. Stock tests on-rails
  vessels against spheres of influence in world coordinates: `OrbitDriver.UpdateOrbit` (UPDATE) →
  `CheckDominantBody(referenceBody.position + pos)` → `FlightGlobals.getMainBody`, which our prefix
  (`OriginRoot.GetMainBodyPrefix`, OriginRoot.cs:455 at `dd24b74`) walks with stock's `inSOI` from the root:
  `(pos − body.position).sqrMagnitude < SOI²` → `RecalculateOrbit`, which rewrites the orbit from those state vectors.
  At 1e24 L's planet (`PGSlot01`, SOI 5.0e6 m) and its moon (`PGSlot20`, SOI 4.1e5 m) fall on one world point, so
  all six orbiters of L (973.8 km) went hyperbolic about the moon 40 ms after the move ("On-Rails SOI Transition from
  PGSlot01 to PGSlot20"), flipped back at every later move (48 transitions in the case), and kept the damage: SMA
  −1.9 % to +3.3 %, eccentricity 0.067–0.086. None at 1.5e21 or 2.4e22, but this save has no orbiter of a small sphere:
  Gilly (126 km) sits under the 1.5e21 step and Mun, Minmus, Ike, Pol and Bop (1.0–2.4e6 m) under the 2.4e22 one, so
  orbiters there are exposed in stages A and B. The same holds inside the home galaxy whenever FD17 puts the root
  1e20–1e21 m from Kerbol (a flight to a far star): measured 2026-12-10, it damages Gilly's edge orbiters from 3e20 m
  (below).
- **R23: a gap ship near a far point anchor is carried relative to a star D away.** On the build tested a
  scene-change relayout captures gap ships relative to the nearest shown star (`GapCarry.Capture`, GapCarry.cs:77–84,
  from `OriginRoot.Relayout` :751/:765 through `MoveTo` :663), so their place is rounded to D's step. The 100 m pair fell
  onto one point at flight start (a collision if both were loaded) and came home 227 km, 6,632 km and 4.85e8 m apart;
  the 1e18 control kept 100 m at the anchor and lost it on the way home (128 m step). Flying step 4 (PR #22, merged
  during the probe) passes the anchor ship at flight start (`CaptureWithAnchorShip`); what it leaves is measured
  2026-12-10 (below). `GapCarry.SelfAnchor` (GapCarry.cs:112–117) also bases the point on the nearest star with an
  offset of D metres, so each re-anchor moves a lone ship's galactic place by a few steps (2.5e7 m between flight and the
  Tracking Station at 2.4e22). Fix to propose: a point anchor as a capture reference (ships nearer the anchor place
  than to any star carried relative to it, their records keyed to the point), and `SelfAnchor` based on the current
  point anchor while the ship is nearer to it than to any star.
- **MG12, as M0.1 leaves it.** Drawing works across galaxies unchanged: no dormant renderers or orbit lines are needed
  for errors or cost (to 2.4e22 m at least). The dormant rule is about orbits instead: while the root is far from a
  system, its on-rails vessels must not take stock's world-space SOI test. Proposed: a prefix on
  `OrbitDriver.CheckDominantBody` for vessels on rails that tests in the reference body's own frame (leave when
  `|orbit.pos|` passes the body's SOI, enter a child when `|orbit.pos − child.orbit.pos|` at the same UT is inside the
  child's), exact at any distance. Fallback if that patch proves fragile: skip the test for vessels whose star is more
  than 1e19 m (a 2 km step) from the root, and let it run when the root comes back.
- Test notes. The bridge's save keeps the Space Center as the start scene, so stock F9 after it loads the Space Center;
  the probe saves with stock's F5 (`/origin/f5`). The look rotation lines come at Tracking Station loads after a flight,
  at home as at 1e24 (two pairs 0.1 s apart).

#### M0.1 on flying step 4 (2026-12-10)
Fly-3, `mg-probe-m01` with `main` at `4d57a2c` (flying step 4, PR #22) merged; save `pgm01b` (a fresh `pgfly` copy);
output `test-output/multi-galaxy-2026-12-09/m01/run3/` (R22, R23, ftcheck) and `run4/` (memory). Measured only.

**R22 in the home galaxy.** `mg01.py smallsoi` put six orbiters on small spheres: Gilly (sphere 126 km) at 23, 100 and
120 km from its centre, Ike (1,050 km) at 180 km, the Mun (2,430 km) at 250 km, L's moon `PGSlot20` (415 km) at 170 km.
Each `soi<D>` case moves the root so Kerbol is D away, warps 30,000 s in the Tracking Station, flies `M01-Far` at the
anchor for 15 s, brings the root home and compares the saved orbits. Steps are per axis along the probe direction.

| D (m) | Step | On-rails SOI transitions | Result |
|---|---|---|---|
| 1e20 | 8–16 km | 0 (two runs) | all kept |
| 3e20 | 16–33 km | 1 | **Gilly 120 km flipped to Eve** (SMA 30.4e6 m, e 0.557, kept after the move home); Gilly 100 km kept in the first run |
| 7e20 | 33–131 km | 0 | the rest kept (Gilly 23 km, Ike, Mun, L's moon) |
| 1e21 | 33–131 km | 1 | **Gilly 100 km flipped to Eve** (SMA 31.6e6 m, e 0.551) |
| 1.5e21 | 65–262 km | 0 | the rest kept (both Gilly edge orbiters were already on Eve) |
| 2.4e22 | 1.05–4.2e6 m | 4 | the flipped 100 km orbiter, now on Eve near Gilly, fell into Gilly's sphere and out twice: SMA +0.17 %, e +0.0023 |
| 1e24 (ftcheck, 3 visits) | 3.4e7–1.3e8 m | 18 per visit, 18 back | 10 Kerbin→Mun, 6 L planet→L's moon, 2 Eve→Gilly each visit; L's sampled orbiter came back with SMA 0.28 % off |

- **Today's game damages small-moon orbiters near the edge of the sphere once the root is about 3e20 m from their
  star.** The galactic centre is 2.5e20 m from Kerbol and the disc's far side about 7e20 m, so a flight to a star
  across the home galaxy (FD17 moves the root there) is enough, with the home system on rails behind it. At 1e20 m
  nothing flipped. The flip is permanent: the orbit is rewritten about the parent and stays there when the root comes
  home.
- The rule the numbers follow: the risk is an orbiter's margin, not its sphere's size. One closer to its sphere's
  edge than about one step can be seen outside (|rel′| can exceed |rel| by 0.87 steps), so a Mun orbiter 6 km inside
  the Mun's sphere is as exposed at 3e20 m as Gilly's 120 km one; one within about a step of a moon's sphere can be seen inside
  it (the entries at 2.4e22 and 1e24). Orbiters well inside (Gilly 23 km, Ike 180 km, Mun 250 km, L's moon 170 km)
  round to the moon's centre or stay inside, and were kept to 2.4e22 m.
- MG12's fallback threshold (skip the test while the star is more than 1e19 m from the root, a step of 1–2 km)
  would cover these cases; an orbiter within 2 km of a sphere's edge could still flip, so the frame-local test is the
  fix to prefer.

**R23 after flying step 4** (`d1.5e21` again, the 100 m pair placed 5e12 m from the anchor):

| Pair spacing | Placed | Flight start | F9 | Tracking Station focus | Menu reload | Home |
|---|---|---|---|---|---|---|
| 2026-12-09, `dd24b74` | 100.0 | **0.003 m** | – | – | – | **227 km** |
| 2026-12-10, `4d57a2c` | 100.0 | 99.999 m | 100.006 m | **0.0022 m** | **1,465 km** | **1,680 km** |

- Flight start is fixed: the anchor ship sits 1e13 + 0.08 m from the root (day 1: 41 km off) and the pair keeps
  100 m; F9 keeps it. The Tracking Station focus (`OnTarget` → `MoveTo`, OriginRoot.cs:1210 on `4d57a2c`) still passes
  no anchor ship and drops the pair onto one point; the menu reload and the move home (:1184, :1191) scatter it.
- `SelfAnchor` still bases the point on the far star: F9's re-anchor moved it by up to one step per axis (65–131 km)
  and the Tracking Station's by one to four steps per axis.
- **New with flying step 4:** with an anchor ship, `Relayout` skips `Kept` for every gap ship (OriginRoot.cs:762 and
  :777), so a gap ship far from the anchor ship is captured again from its state about the far root, which carries
  D's step. The 100 m pair parked in the gap near home (1.5e13 m from the home root) read 99.98 m at the start of the
  day and 0.39 m (1.65 m spread while flown) at the end, after the day's far flights; on `dd24b74` it kept
  100.008 m at 1.5e21 and 100.011 m at 1e24. Read from the code; not isolated to one flight.
- Saved orbits of the 28 vessels and the landed places came back exact at 1.5e21 (gap ships excepted), and the
  case had no SOI transition.

**Frame time at 1e24** (`ftcheck`, home and 1e24 alternated three times, flight p50): 1e24 3.2, 3.6, 3.9 ms; home
3.9, 3.8, 3.8 ms. The far flight is not slower; day 1's 7.2 ms was the host's load (a 30-core build ran then).

**Memory** (`run4/`, one fresh KSP; `mg01.py memhome memfar memhome memplain`). A round: the Tracking Station, the
root moved (home: to L's star; far: 1.5e21, 2.4e22, 1e24 in turn), `M01-Far` placed at the anchor and flown, the
Tracking Station, the root home, a save; `plain` flies a Mun orbiter with no root move. Mono is the used heap after a
full GC; RSS + swap is from `/proc/<pid>/status`; the census is `GET /leaks` (objects from earlier scenes still
alive).

| Loop (6 rounds each) | Mono, MB | Mono per round | RSS + swap, MB | Census added: vessels and protos / PartSets / CommNet networks |
|---|---|---|---|---|
| home | 1,246 → 2,047 | 134 (179 first, then 118–127) | 5,039 → 5,652 | 516 / 366 / 12 |
| far | 2,047 → 2,800 | 126 | 5,653 → 6,450 | 516 / 366 / 12 |
| home | 2,800 → 3,539 | 123 | 6,414 → 7,195 | 516 / 366 / 12 |
| plain (no root move) | 3,539 → 4,281 | 124 | 7,066 → 8,469 (swap to 966) | 516 / 366 / 12 |

- **Far trips leak no more than home trips**, and root moves add nothing: the four loops keep the same 123–126 MB of
  Mono and the same objects per round, and Unity's native memory stays flat (2,103 → 2,136 MB).
- What every loop keeps is the open leak of `docs/looks-plan.md` ("Mono heap size": earlier scenes' vessels never
  collected): here about 86 vessels, 61 PartSets and 2 CommNet networks per round of four scene loads in a 53-vessel
  save, about ten times the 12 MB per reload trip measured in P4. Not part of M0.1; worth a look before long sessions.
- The R22/R23 run (`run3/`, one KSP, ten cases with 30,000 s warps) went from Mono 2,471 to 6,834 MB and RSS + swap
  from 6,446 to 11,100 MB (swap to 2,086 MB while another KSP shared the host), the same leak per scene load.

Test notes: `smallsoi`'s rover launches from the SPH cleared the runway, so the home rover is gone from `pgm01b` and
the case reports it missing. `orbitL` and `gapPairL` failed in the 1.5e21 rerun from damage done earlier the same day
(ftcheck's 1e24 visits and the far flights), not by that case.

### Step 1: Core: the universe
- `Core/Universe/`: `Universe` (the catalogue from the seed and `Universe.Version`), `GalaxyDescriptor` (index, seed,
  role, type, host, centre in whole ly, orientation, stellar mass, size, name), `GalaxyId`, `UniverseTemplate` (version
  1 roles, stage A and B), `UniversePosition`.
- `UniverseLayout`: `GalaxyLayout` generalized to anchors and stars in any member (MG6), the same-galaxy path
  unchanged; `LayoutAnchor`'s 11-part point line.
- The resolver: `GalaxyObjects` by seed (`KindOf`, `TryStar`, `TryPosition`, `TrySystem`, `PoolFor`, `SphereOfInfluenceM`)
  through the universe; a member whose model is not built yet is `NotAvailable`, never a wrong star.
- `HomeSystem.IsHome` seed-aware (MG6), and every one of its 49 calls checked; `PositionOf`'s "whatever the seed"
  fallback (`GalaxyObjects.cs:100-102`) limited to member 0.
- `SkyFrame.ForSystem` per member (MG6).
- `GoldenCheck --universe <seed>`: the catalogue as text; a golden section for four seeds.
- **Tests:**
  - every existing golden section byte-identical; home's layout, sky frame and resolver results unchanged;
  - the catalogue the same under .NET and Mono, every member's seed distinct, member 0's seed the save's;
  - every member's VBIDs resolve to it, and foreign VBIDs never resolve to home stars; every member's reserved indices
    (home's and the centre's) resolve to that member, never to Kerbol;
  - no two members' extents overlap, for every template draw of a thousand seeds;
  - cross-galaxy offsets against a 28-digit reference within the double step of the offset; same-galaxy offsets exactly
    as `GalaxyLayout` gives them today;
  - the anchor lines round-trip bit-exactly, the 10-part line read as home.

**Built:** not yet.

### Step 2: Core: galaxy models
**2a (stage A): irregulars and dwarf spheroidals.** **2b (stage B): spirals with bulges and bars, ellipticals.**
- `GalaxyModel` per type (MG7), its sector size and core cap; `StarQuery`'s extent check per shape.
- `StellarPopulation` per type (MG8), in `SystemGenerator` and `StarEstimate` both; region names per type (`RegionMap` for discs as today; core, envelope and
  outskirts for spheroids; bar and knots for irregulars), names on their own streams.
- `DeepSkyGenerator` per type: globular clusters by the type's specific frequency, nebulae by its star formation (none
  in spheroids).
- Central black holes per member (MG9); `GalaxyObjects.PoolFor` and the SOI from them.
- `GoldenCheck --census` per member: stars, sectors, densest sector, FD20 pairs; golden sections per type (sector counts
  and 20 full systems each).
- **Tests:** home unchanged; every model's summed expected sector counts (no stars generated) within 5 % of its
  catalogue star total, over every sector for dwarfs and on a sampled grid for spirals (an M31-like member has about
  2e9 sectors); no sector over `MaxStarsPerSector`; population ranges per type (dwarf spheroidal ages over 10 Gyr,
  [Fe/H] around −1.5 to −2; irregulars younger and around −0.5 to −1); `StarEstimate` equal to the generated primary for
  a sample per population; FD20 failures counted; .NET and Mono identical.

**Built:** not yet.

### Step 3: the universe in the plugin
- `GalaxyScenario`: `universeVersion`, `otherGalaxies`, "Galaxies visited"; migration of old saves (MG11).
- One `UniverseContext` replacing the 12 per-site generators; every lookup through the resolver.
- `OriginRoot`: positions and anchors through `UniverseLayout`; the dormant rule (MG12) if M0.1 asks for it.
- Loads of other galaxies' systems: the galaxy map's load, the Tracking Station's focus, flight records (flying step 4).
- Jump across galaxies behind a dev switch only (the player setting comes in step 7).
- **In game (`mg3.py`, `pgmg`):** load a cloud's system into group 1 from home; a dev Jump there; the anchor in the
  cloud, Kerbol 1.5e21 m away; Space Center, VAB, Tracking Station focus on home and the cloud; F9 and a main-menu
  reload in the cloud; a gap pair there (a point anchor in another galaxy) docks; Jump home: home vessels, landers within
  1 cm, gap records exact; an old save migrated. Regressions: `fly2.py`, `p4step2.py trips`, `p4exit.py round`.

**Built:** not yet. **In game:** not yet.

### Step 4: the sky
- The viewer's own galaxy from its model (`FarSkyModel` per type: spheroids are not separable in height, so their rays
  integrate the 3D profile directly; dwarfs are small, so this is cheap).
- External galaxies in the far tier (MG13), their patches at the face resolution (0.044° per texel), calibrated by
  luminosity, dimmed by the viewer's dust; `FarSkyPopulation` per population (old populations have no bright blue stars).
- The far-sky key gains the universe version, so cached bakes rebuild.
- **Offline:** panoramas from home, a cloud, a dwarf spheroidal (and the large spiral in stage B); bake time within
  1 s more than today's for any view.
- **In game (`mg4.py`):** the same views in KSP; the direction of the home galaxy's centre in a cloud's sky against the
  layout's direction to the home centre's position (FD10 across galaxies, under a pixel).

**Built:** not yet. **In game:** not yet.

### Step 5: the galaxy map
- The universe level (MG14): view width to 2e6 ly in stage A, 2e7 ly in stage B; the transition at three times the
  focused galaxy's diameter; markers, labels, picking; the focus moves to the galaxy zoomed into.
- `PGMapVolume`: a per-galaxy transform and a spheroid branch; impostors; at most three ray-marched galaxies a frame.
  One shader bundle rebuild, booked against the deep-sky and surface-features work.
- **Budgets:** ≤ 2 ms GPU at 1080p for the volumes together; ≤ 1 ms CPU a frame at the universe level; galaxy images
  and layers baked on the map worker, at most one per frame uploaded.
- **In game (`mg5.py`):** universe view screenshots; zoom from home's stars out to the group and into a cloud's stars;
  frame times; the fallback with the volume off.

**Built:** not yet. **In game:** not yet.

### Step 6: UI and records
- The navigator's galaxy picker and galaxy list; `JumpTarget` resolving any member's VBIDs (the `OtherGalaxy` kind
  becomes "switch galaxy and jump") and galaxy IDs; star codes per galaxy (MQ4); favourites across galaxies (the hidden
  count goes); the detail pane's galaxy line.
- The Tracking Station: a galaxy level above stars when more than one galaxy holds vessels; a galaxy filter;
  "Systems in KSP" with galaxy names.
- "Galaxies visited" in the Galaxy tab.
- **In game (`mg6.py`):** search and jump by VBID and galaxy ID; favourites from two galaxies; the Tracking Station list
  with vessels in home, a cloud and a dwarf; Fly on a parked vessel in another galaxy.

**Built:** not yet. **In game:** not yet.

### Step 7: travel between galaxies
- `TripRoute`: another galaxy allowed for Jump under `allowIntergalacticJump`; Cruise refused ("Too far to cruise:
  <years> at <speed>").
- The drive card and the approach guard across galaxies (flying steps 4 and 5, with universe positions); the UT warning
  (MQ12).
- Arrival aiming from the origin's direction across galaxies; "Galaxies visited" written on arrival.
- The wormhole hook: when the flying plan's wormhole step lands, intergalactic pairs per MQ7 (that step owns the
  bodies; this one owns which galaxies they join and where their mouths sit).
- **In game (`mg7.py`, `pgmg` and `pgmgcareer`):** home → cloud → dwarf → home by Jump: same vessel, REF, orbit as
  planned, the skip one jump day, records; Cruise refused with its reason; a career copy: World Firsts in the cloud's
  system, contracts home only, no exceptions.

**Built:** not yet. **In game:** not yet.

### Step 8: stage A exit tests
`tools/ingame/mgexit.py`, results in `docs/multi-galaxy-results.md`: the exit list at the top; 10 trips across galaxies
and back in one session (memory as P4 step 8 measures it); budgets (no per-frame cost at home when no other galaxy is
loaded; map and sky as above); regressions (`flyexit.py`, `p4exit.py`, `dpool.py load map`, `dsstep4.py`).

**Built:** not yet. **In game:** not yet.

### Step 9: stage B
Step 2b's models; their skies and map looks (the large spiral's bulge and dust, ellipticals' smooth light); the
1.4e8 M☉ black hole system (its SOI, S-star and Singularity look from deep-sky step 4); the exit list re-run with the
large spiral and a compact elliptical.

**Built:** not yet. **In game:** not yet.

## Test strategy
- **The home galaxy is the first test.** Every existing golden section byte-identical under .NET and Mono, at every
  commit; `GeneratorVersion` 1; existing saves load with the same stars, systems and layout.
- **Core** (`dotnet test`, .NET and Mono): the catalogue, seed derivation and the resolver; universe offsets against a
  28-digit reference; per-type sector counts against the model's integral; populations per type; FD20 in every core;
  the anchor lines; the universe version gate.
- **Offline pictures:** type sheets (M0.4), sky panoramas (M0.3, step 4), CPU reference renders of the map volumes
  (step 5), compared by eye and kept in `test-output/multi-galaxy/`.
- **In game:** one script per step (`mg0.py` … `mg7.py`, `mgexit.py`) in the style of `fly2.py` and `p4step2.py`:
  a results JSON and pictures, dev routes in a `Dev/UniverseProbe.cs`.
- **Each cross-galaxy check reads:** the vessel's REF and orbit; the anchor's galaxy and the layout; Kerbol's and the
  other group's distance from the root; the ledger; exceptions and PQS restarts in `KSP.log`.
- **Not automatable:** the taste of the galaxy looks and skies (owner review sheets).

## Order and branches
1. **This plan and research 31** go to `main` as docs (branch `multi-galaxy-plan`).
2. **Before any build:** the flying plan's steps 4–6 merged. Step 4 rewrites `OriginRoot`, `GalaxyLayout` and the
   anchors that MG6 and MG12 change, and adds the flight records step 7 extends; building both at once would collide in
   those files.
3. **Probe M0.1** needs one KSP slot and `main`'s code only; it can run any time a slot is free.
4. **Steps 0 (offline), 1 and 2** are Core only, on a `multi-galaxy` branch from `main` in its own worktree, after
   flying step 4 merges. They can run beside the surface-features waves: their files are disjoint except the golden
   file, `GoldenCheck` and one hook in `SystemGenerator.cs` (below).
5. **Steps 3–8** after the flying plan's step 6. Step 4 here (the sky) after the deep-sky plan's step 1 (the eye look),
   which changes how faint light is coloured. Step 7's wormhole part after the flying plan's wormhole step and
   deep-sky step 6. If MQ13 is accepted, steps 1, 2a and 4 (with the sky's plugin wiring only) can merge first.
6. **Step 9** after step 8 and the owner's review of stage A.
7. **Installs:** `Galaxy-1` (a copy of Almost-Stock) for this work; one lock per install; KSP checked by its folder.

**Overlap with the surface-features plan** (`docs/surface-features-plan.md`):
- `SystemGenerator.cs`: MG8 adds one call where the age and metallicity are computed; surface features add no draw there
  (SFD1). Neither adds draws. Agree the merge order per wave.
- `tests/golden/sectors.txt` and `GoldenCheck`: surface waves regenerate surfaces in every section, ours included; ours
  adds sections. Regenerate after each merge; never hand-merge the file.
- The planet state (SFD1) reads a system's age and metallicity, so old, metal-poor galaxies give quieter, rarer worlds
  without any change there. The surface variety audit and the 30 forbidden combinations should also run on a sample of
  each galaxy type once step 2 lands (a request to that plan, not a conflict).
- `KspMapper` (W25) and `Pool/BodyReskinner.cs` (W29): MG9's SOIs go through `GalaxyObjects.PoolFor` and the existing
  ProxyStar clamp, not the mapper; one line in `BodyReskinner` at most.
- Shader bundles (W41 and step 5 here): one branch rebuilds at a time.

## Not in this plan
- Cosmology: expansion, redshift, lookback time, light-travel delay, the cosmic background.
- Galaxy motion: rotation over time, the large neighbour's approach, mergers, tidal streams, a disrupted dwarf inside
  the home disc (the real Sagittarius dwarf).
- Overlapping galaxies: a satellite inside its host's disc or halo (the real M32 against M31). They need star queries
  merged across members (MG5).
- Stellar haloes beyond the generator's extent: intergalactic space is empty of stars.
- Gravity beyond stock: dark-matter haloes, galaxies' gravity on ships, lensing by galaxies.
- Resolved stars of other galaxies in skies (optional later: a cloud's brightest supergiants).
- Intergalactic objects: rogue stars, gas, quasars and active nuclei.
- Stage C (nearby groups, giant ellipticals, lenticulars) and an endless universe.
- Changes to the home galaxy: a bulge, a bar, its density, its satellites inside the disc.
- Science, contracts or resources specific to other galaxies.
- New KSP bodies (wormhole bodies are the flying plan's W1).
- Real Solar System scaling (the flying plan's "Later").
- A universe the player designs, or a shared universe between saves.

## For the other docs, later
- **`docs/determinism.md`:** the universe stream and derived galaxy seeds; `Universe.Version` and frozen models; the
  per-type golden sections; the rule that home's sections never change.
- **`docs/how-it-works.md`:** a universe section (catalogue, galaxy IDs, models, populations, the sky and map), and in
  "Known limits": travel between galaxies only by Jump or wormhole.
- **`docs/flying-plan.md`:** "Later: wormholes" gains intergalactic pairs (MQ7); the approach guard and flight records
  work across galaxies.
- **`docs/deep-sky-plan.md`:** "Not in this plan: other galaxies in the sky" points here; the volumetric map gains
  several galaxies (step 5 here).
- **`docs/HANDOFF.md`:** a "Multi-galaxy" row in the phase table.

## Review notes (2026-12-09)
The plan and research 31 were reviewed by their author in three passes before commit: as an astronomer, as an
engine and codebase reviewer (precision, determinism, saves, cost), and for scope and completeness. Not yet reviewed by
the owner or by anyone else.

**Fixed in review.**
- Astronomy: the clouds' magnitudes (V 0.1 and 2.3, not 0.9 and 2.7); the home galaxy from a cloud (34° × 19°, not "a
  third of the sky"); a dwarf's view of its host (7–30°); the large spiral's star count (2.4 times home's, not 1.7);
  real dwarf counts behind MQ3, checked against the Local Volume Database; the small cloud's host (the large cloud);
  half-light radii stated as circularized; the dwarfs' measured [Fe/H] from the catalogue; the Sérsic deprojection's
  attribution.
- Engine: `HomeSystem.IsHome` ignores the seed (MG6, step 1); `StarEstimate` repeats the population draws (MG8,
  step 2); the second float line in scaled space at 1.1e23 m (M0.1); the black-hole mass at which a body reaches the
  root (9e9 M☉, not 1.4e10); the rounding at 1e7 ly (2e7 m); periods about the root; the far-clip reference (deep-sky
  C0.7); the sector-count test's cost (2e9 sectors for a large spiral); line numbers.
- Scope: members never overlap (MG5) instead of an unstated "smaller galaxy wins" rule; anomalies (MG15); distance units
  (MG17); overlapping galaxies and stellar haloes in "Not in this plan"; an early sky-only milestone (MQ13); the
  `otherGalaxies` switch locked so no vessel is stranded.

**Not fixed: open until a step or a source settles them.**
1. **Kerbol 1.5e21–5e22 m from the root.** Probe M0.1 (step 0) ran it: drawing and scenes need nothing; on-rails
   orbits in far systems do (R22, and the MG12 rule proposed there), and so do gap ships near a far point anchor
   (R23). R22 already reaches today's game: Gilly's edge orbiters flip to Eve with the root 3e20 m from Kerbol.
2. **Model coefficients from memory:** the Prugniel–Simien and Lima Neto coefficients, the ellipticals' Sérsic spread and
   [Fe/H], and M32's black-hole mass (about 2.5e6 M☉ in the literature against 1.3e6 from Kormendy & Ho) are
   UNVERIFIED; step 2 checks them before a model ships, since shipped models are frozen.
3. **Views of the home galaxy from outside are derived only** (V −3 from the large cloud, 3.0 from the large spiral);
   no published estimate was found to compare with. M0.3's panoramas are the check.
4. **The sky's cost in a dense core** (the near tier's star budget, §6.3 of research 31) and the external-patch bake
   time are estimates until M0.3 and step 4 measure them.
5. **Stars per solar mass:** the plan scales every galaxy at the home generator's 1.74 stars per solar mass of real
   stellar mass, which is lower than the real ratio (a deliberate choice: galaxies stay consistent with home). The
   owner may prefer real ratios (MQ9).
6. **Satellite planes** (the Milky Way's and M31's satellites lie near thin planes) are not modelled: directions are
   random per seed.
7. **Older builds and new saves:** an older build loading a save whose layout anchor is in another galaxy places the
   anchor as a home star; nothing can guard against that from the new build's side. Stated as unsupported (MG11).
8. **The flying plan's step 4** (flight records, the approach guard) is being built; this plan assumes its star query
   and anchor code generalize per member. Re-check MG6, MG12 and step 7 when it merges.
9. **The UT budget** (research 31 §8.2) is warned about, not prevented; fast-drive players can still spend it.
