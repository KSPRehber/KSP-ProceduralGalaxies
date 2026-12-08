# Flying plan: flying between stars

> **Status (2026-12-08): accepted by the owner** (F3, F4, F6–F10 and W1–W7 as recommended below). **F1 superseded the
> same day:** the accepted squeeze curve was centred on home, and far from home it put neighbouring stars' spots closer
> together than their SOIs, so flights between neighbours failed beyond about 40–140 ly from home. FD3 now centres the
> curve on a layout centre that follows the player (FD15). The owner accepted the new rule (option 4 of "Why a moving
> centre") the same day, with F2 and F5 as recommended; star density stays realistic (see F1). Nothing built. Written from research 28 (`docs/research/
> 28-flying-between-stars.md`), research 09 and 25, `docs/p4-plan.md` (P4 steps 1–7 built, step 8 running),
> `docs/double-pool-plan.md`, and the code on `p4-travel` at 241565c.
>
> **Owner direction (2026-12-08):**
> - Ships fly across the gap to loaded and unloaded stars, with maneuver-node help.
> - Flying and warp drives become the main way to travel.
> - Cruise and Jump stay as they are for now, and are re-themed later as wormholes and anomalies.

Today a generated system's star sits about 1e13 m from Kerbol on a fixed orbit, and a ship can already fly there. This
plan makes that a real way to travel:
- every star gets its own spot in Kerbol's space;
- a ship can aim at any star, loaded or not, and the system loads before the ship gets there;
- the Travel tab plans the burns;
- warp drives from other mods carry ships to far stars.

**Exit** (step 6):
- home → a near star by rocket, flown with the helper's nodes;
- home → a far star by warp drive (Blueshift);
- a generated star → another, unloaded one, by drive. The destination loads on approach.
- a ship whose destination is unloaded while it is on its way still arrives at the right star;
- ships that drift out of a system stay near their star;
- a save and reload in the gap, and an old save migrated;
- far from home: a drive flight to a star 1,000 ly out, then on to its nearest neighbour after the layout re-centres;
- no exceptions; P4's tests still pass.

Stock references (`acs/Type.cs:line`) are to the decompile research 28 used. Anything not confirmed in code or in game
is marked UNVERIFIED.

## Decided

- **O19d (owner, 2026-12-08):** crossing the gap by flying is allowed.
  - There is no notice.
  - Only the flight time goes on the clock: nothing is added for the real light-years.
- **Main way to travel (owner, 2026-12-08):**
  - flying, with rockets for near stars and warp drives for the rest;
  - help with maneuver nodes for both;
  - unloaded stars reachable;
  - warp drive support is core work here, not P4's optional step 9.
- **Cruise and Jump** keep working unchanged until the wormhole and anomaly design (section "Wormholes and anomalies").

## Words used

- **The gap:** Kerbol's space outside every loaded star's sphere of influence (SOI). A ship there orbits Kerbol.
- **Spot:** where a system's star sits in Kerbol's space. One per system for a given layout centre, not per group or
  per trip.
- **Layout centre:** the star the squeeze curve is centred on. It starts at home and follows the player (FD15).
- **Squeeze curve:** how a star's real distance from the layout centre becomes its spot's distance from the centre's
  spot.
- **Linear zone:** the part of the curve near the layout centre where real distances are kept to scale (1e14 m across
  in KSP).
- **Re-centring:** moving the layout centre. Every spot is computed again; ships in the gap move with the spot they are
  heading for.
- **Approach radius:** the distance from a spot at which an unloaded star is loaded for a ship coming in (default
  2 × the star's SOI).
- **Approach guard:** the code that slows time warp and loads the star when the active ship nears the approach radius.
- **Flight record:** what the mod keeps about a ship flying to a star: the ship, the star, and the planned arrival.
- **Kept group:** a slot group whose star a recorded ship is flying to. Loading another system there warns first.
- **Drifter:** a ship that left a generated star's SOI on its own and now orbits Kerbol near that star's spot (P4 step
  3's open item).
- **Drive:** a warp drive from another mod (Blueshift, KSP Interstellar Extended, USI), supported by reflection.

## The player's view

**By rocket, to a near star:**
1. Pick a star as the destination (as today, `Navigation.SetDestination`, `Navigation.cs:61`).
2. The Travel tab's new "Fly there" section shows:
   - the spot's distance;
   - a few departure speeds, each with its Δv, its game time and its real time at full warp;
   - whether the star is loaded.
3. If a slot group is free (no vessels to park), the star loads at once and becomes a normal stock target. Otherwise
   the tab offers "Load now" (naming what leaves KSP), or flying to the spot without loading.
4. "Plan transfer" adds stock nodes: the escape from where the ship is, then the burn onto the path to the star.
5. The player flies the burns and time-warps.
   - Out in the gap, "Plan correction" adds a small node.
   - Near the star, time warp slows; if the star was unloaded it loads now.
   - Stock shows the encounter, and "Plan capture" (built in P4 step 6) adds the capture node.
6. The clock shows the flight time: about 100–500 game years for the nearest stars, 1.4–14 real hours at full warp.

**By drive, anywhere:**
- The tab's "Drive" card shows:
  - the heading to the star or its spot;
  - the distance;
  - the arrival time at the drive's speed;
  - where to drop out.
- The drive mod does the flying. At the star's SOI edge the mod stops the drive and time warp. Stock then takes over
  as for a rocket.
- A drive at light speed takes about 1.5 game days to a neighbouring star and at most about 72 to the farthest star,
  0.3–16 real seconds at full warp.
- Far from where the layout is centred, planning a flight first re-centres it: a reload of 2–4 s, as P4's trips with a
  reload take. Nothing else changes for the player.

**Cruise and Jump** stay in the tab below "Fly there", unchanged, until they are re-themed.

## Where this starts

- **P4** (built, `p4-travel`):
  - the travel transaction, insert and re-skin trips;
  - the gate;
  - the Travel tab and the confirm window;
  - the departure and capture helpers (`Travel/DepartureBurn.cs`, `Swap/ManeuverHelpers`);
  - planet targeting (`Travel/ArrivalTargeting.cs`);
  - progress records per system;
  - the vessel ledger.
- **Double pool** (built):
  - two slot groups, each with its own star (`PGSlot00`, `PGSlot40`);
  - loads in flight while the active vessel is in Kerbol's frame (`Swap/SystemLoader.cs`), split over frames
    (`Swap/SplitLoad.cs`);
  - a sticky group per system (`GalaxyScenario.LastGroupOf`, `GalaxyScenario.cs:170`);
  - dormant groups (`Pool/DormantGroups.cs`).
- **Hidden slots** leave their parent's `orbitingBodies` (`BodyReskinner.cs:1096`), so patched conics never see an
  empty group's star.
- **The fixed layout:** both stars on one circular, uninclined Kerbol orbit at `ProxyDistanceM` = 1e13 m, opposite
  each other (`PoolInjector.cs:296-298`, `PoolLayout.cs:22-49`). The SOI is `min(4e12, 0.4 D)` (`PoolLayout.cs:49`).
  The mapper drops any orbit whose apoapsis plus SOI exceeds 0.9 × 4e12 m (`KspMapper.cs:168`).
- **Sky frames:** each system has its own random galactic orientation (`SkyFrame.ForSystem`, `SkyFrame.cs:82-95`);
  home's is a fixed 60.2° tilt (`:79`). Travel aiming uses the destination's frame (`TripPlanner.cs:260`, `:329`).
- **Research 28** settles the stock questions on paper:
  - scaled space keeps its own origin, so map view stays precise near the camera;
  - physics near a body does not depend on the gap;
  - stock's encounter search covers 1e13–1e16 m;
  - time warp drops to 50× before a predicted SOI change.

  Its eight probes become step 0.

## Decisions (proposals)

1. **FD1. One spot per system, from the saved layout.** A spot is a point on a circular Kerbol orbit. Every spot
   follows from the layout centre (a star), the layout's epoch and the curve version, which are saved together
   (`LAYOUT`). Nothing is pinned per star.
   - Why fixed between re-centrings: ships heading for an unloaded star, and drifters, always have one place that will
     hold their star (research 28 §2.3).
   - Why saved as one layout: a later change to the curve cannot move a star under ships aimed at it (the save keeps
     its curve version), and a re-centring moves every spot by one rule (FD15).
2. **FD2. Stars move on their orbits, and that is accepted.** A KSP body must orbit something, so a spot drifts:
   - 342 m/s and 18° per 1,000 years at 1e13 m;
   - 108 m/s and 0.57° per 1,000 years at 1e14 m;
   - 56 m/s and 0.08° per 1,000 years at 3.7e14 m.

   Everything that aims (the helper, the approach guard) uses the spot's position at the arrival time. Each
   re-centring puts every spot back on its direction at the new epoch.
3. **FD3. Squeeze curve, centred on the layout centre (owner question F1; replaces the home-centred curve the owner
   accepted first).** A star's spot is the centre's spot plus `F(d)` along the star's real direction from the centre,
   where d is its real distance from the centre:
   - **Linear zone:** `F(d) = k · d` out to `R_lin` = 1e14 m. The scale k follows the star density at the centre:
     `k = 2.5e12 m/ly × (n / n_home)^(1/3)`, never below 2.5e12. That is 2.5e12 m/ly at home (a 40 ly zone, as first
     accepted) and 7.2e12 m/ly at the galactic centre (0.096 stars per cubic light-year against home's 0.004, a 13.9 ly
     zone). Either way a typical nearest neighbour (3.5 ly at home, 1.2 ly at the centre) sits about 8.7e12 m away, and
     the zone holds about 1,100 stars.
   - **Beyond:** `F(d) = R_lin · (d / d_lin)^p`, rising to `C` = `D_max` / 2 at 120,000 ly (the most any star can be from
     any centre: stars reach 60,000 ly from the galactic centre, `GalaxyParameters.cs:40`). p is 0.20 for a centre at
     home.
   - **Kerbol stays at KSP's origin.** The centre's spot is placed so that home lands where the curve puts it:
     `spot(centre) = −F(d_home) · u`, with u home's direction from the centre. With the centre at home this is the
     original curve.
   - **Floor:** no spot closer than 1e13 m to Kerbol (pushed out along its direction from Kerbol).

   Directions from the centre are exact; between stars inside the linear zone, directions and distances are to scale
   (the floor bends stars within 4 ly of home; with the centre elsewhere it also pushes home's squeezed neighbours
   out to 1e13 m, which matters only once the centre is back near home, when they are to scale again).
4. **FD4. `D_max` = 1e15 m if probes F0.1 and F0.3 pass, else 1e14 m.** Research 28: 1e14 m is tested (M2), and
   1e15 m keeps scene-start placement within about 6 cm. The curve stops at `D_max` / 2, so with the centre anywhere
   and a star on the far side of it no spot is farther than `D_max` from Kerbol. With the 1e14 m fallback, `R_lin`
   drops to 2.5e13 m (10 ly at home) and the curve stops at 5e13 m.
5. **FD5. SOI per loaded system:**
   - `min(4e12, max(1.5e12, 1.5 × E))`, where E is the system's extent (the largest apoapsis plus that body's SOI, as
     the mapper computes it);
   - never above 0.4 × the spot's distance from Kerbol.

   The mapper's 4e12 m rule stays as it is, so no system maps differently (no `KspMapper.Version` bump). Cruise and Jump
   radii are checked against each system's SOI: `R_exit` becomes `min(1e12, 0.8 × SOI)`, `R_entry` stays 2e11 m.
6. **FD6. Two loaded stars must keep apart.** Each star's SOI must be under 0.4 × the distance between the two spots.
   - If the check fails only because both stars are far from the layout centre (squeezed), the load re-centres first
     (FD15) and checks again.
   - Otherwise the load goes into the other star's group (replacing it), or is refused with the reason ("Ilos and Varn
     are too close to be in KSP together").
   - **Too close to fly between (owner question F5):** when the destination's spot lies inside the departure star's
     SOI even after re-centring, the ship cannot leave one SOI before reaching the other. The Travel tab offers "Hop"
     instead: P4's trip transaction (a re-skin trip), with the time the ship would take to fly the real distance at the
     linear scale (by drive if one is fitted, else at 10 km/s).
7. **FD7. Unloaded destinations load early or on approach.**
   - When the player plans a route and a group is free, the star loads at once.
   - Otherwise it loads when the active ship reaches the approach radius. The confirm appears only when the load would
     park vessels.
   - Never while the active ship is inside the radius of the spot of the star being loaded or replaced.
8. **FD8. Flight records, not reservations.** A load into a kept group is never refused; it warns.
   - The warning: "Kerbal X is flying to Ilos. If Ilos leaves KSP now, it loads again when Kerbal X gets near."
   - With fixed spots the ship can no longer arrive at the wrong star; the cost of ignoring the warning is only a later
     reload.
9. **FD9. Only the active ship triggers loads.**
   - Ships in the background pass through an unloaded star's spot as empty space, which is physically what it is in
     KSP.
   - When the player switches to such a ship, the approach guard checks it.
10. **FD10. One sky frame for every system (owner question F3; needed for flying to look right).**
    - **The problem:** spots are placed in home's frame, while each system's sky is turned by its own random rotation
      (`SkyFrame.ForSystem`).
    - **The effect:** seen from a generated system, Kerbol's body and every other star's body sit where that system's
      sky does not show them. A drive pilot aiming at a star in the sky would fly the wrong way.
    - **The fix:** every system uses home's frame. This changes no generated output (`SkyFrame.cs:68-69`), but every
      sky's orientation and the incoming direction of Cruise and Jump arrivals change.
    - **The trade-off:** every system's ecliptic then sits at 60.2° to the galactic plane, as home's does.
11. **FD11. Loaded stars and the destination's spot are drawn where they are.** Their sky points are drawn at the
    body's (or the spot's) direction from the camera, not at the galactic direction, which only matches from home.
    Probe F0.7 measures how large the gap is first.
12. **FD12. Drives stop at the star's SOI edge.**
    - The mod stops time warp and asks the drive to disengage on `onVesselSOIChanged` into a pool star.
    - Blueshift's own rule does not fire there, because its star zone is smaller than our SOI (research 28 §4.3).
    - If probe F0.8 shows Blueshift's `LAST_PLANET` override covers the SOI, use that instead.
13. **FD13. Drives off for the mod's own actions:** Jump, Cruise, in-flight loads and the approach load.
    - Jump and Cruise: a gate row "Warp drive off" (P4 step 9 point 2). Blueshift's locked cruise is stored in the orbit,
      and KSPIE re-applies its saved warp vector after we rewrite an orbit.
    - Loads: the approach guard disengages the drive first.
14. **FD14. Old saves migrate on load.**
    - They get a layout centred at home.
    - Each loaded group's star moves to its system's spot. Vessels in its SOI keep their star-relative orbits and move
      with it.
    - Ships in the gap stay where they are.
    - A `placementVersion` in `GalaxyScenario` records it. The slot layout does not change (no `PoolLayout.Version`
      bump).
15. **FD15. The layout centre follows the player (owner question F1).**
    - **When:** the active ship's star (in the gap: its flight record's destination, or else its nearest spot) is more
      than half the linear zone from the centre (20 ly at home's density), or a load fails FD6 only because of the
      squeeze. The new centre is that star.
    - **Where it runs:** only at a scene change, never in the middle of a flight scene. If the player is in flight, it
      runs as a reload, the way P4's re-skin trips reload (save, edit, `StartAndFocusVessel`; 2.3–2.6 s for the flight
      load in P4 step 2). "Plan transfer", the drive card and the approach load start it when they need it.
    - **What moves:**
      - every spot (computed again from the new centre and epoch);
      - each loaded group's star, set to its new spot at apply, with every vessel in its SOI, landed ones included
        (their orbits and positions are relative to the star and its bodies);
      - each ship in the gap: its position and velocity relative to the spot it is heading for (its flight record), or
        else to its nearest spot, are kept, so its arrival is unchanged. The active ship is moved the same way, in the
        save before the reload.
    - **What does not move:** Kerbol, its planets and every vessel within 1e12 m of Kerbol (the home region counts as
      a spot that never moves); parked vessels (stored relative to their own bodies).
    - **Saved:** `LAYOUT { centre epoch curve k }` in `GalaxyScenario`. F9 to a save from before a re-centring brings
      back that layout together with the vessels as they were then.
    - **Drives:** disengaged first (FD13).
    - **The sky** does not move. FD10 and FD11 do not depend on the layout: FD11 draws loaded stars where their bodies
      are, which near the centre is also their true direction.

## Star spots

**Distances and times with the layout centred at home (the default, FD3).** Near home this is the curve the owner
first accepted; beyond the linear zone it now stops at `D_max` / 2.

| Real distance from the centre | Spot distance | Rocket, 10 km/s from Kerbol | Rocket, 20 km/s | Drive at 1 c |
|---|---|---|---|---|
| 4 ly or less | 1e13 m (floor) | 108 y, 2.8 h | 54 y, 1.4 h | 1.5 KSP days, 0.3 s |
| 10 ly | 2.5e13 m | 271 y, 7 h | 136 y, 3.5 h | 3.9 days, 0.8 s |
| 20 ly | 5e13 m | 542 y, 14 h | 271 y, 7 h | 7.7 days, 1.7 s |
| 40 ly (edge of the linear zone) | 1e14 m | 1,086 y, 28 h | 543 y, 14 h | 15 days, 3.3 s |
| 400 ly | 1.6e14 m | drive only | drive only | 25 days, 5.3 s |
| 1,000 ly | 1.9e14 m | drive only | drive only | 29 days, 6.4 s |
| 4,000 ly | 2.5e14 m | drive only | drive only | 39 days, 8.4 s |
| galactic centre (26,900 ly) | 3.7e14 m | drive only | drive only | 57 days, 12 s |
| farthest star (86,900 ly) | 4.7e14 m | drive only | drive only | 72 days, 16 s |

- **How to read the table:**
  - Game times are KSP years (9,203,545 s) or KSP days (21,600 s).
  - Real times are at 100,000× warp.
  - Rocket times are from research 28 §4.1. The 2.5e13 m and 5e13 m rows are scaled linearly from it, which holds
    because the coast is nearly straight beyond 1e13 m.
  - Δv from an 80 km Kerbin orbit is 5.6 km/s for 10 km/s and 12.7 km/s for 20 km/s.
  - Beyond 40 ly the curve is `1e14 m × (d / 40 ly)^0.20`, reaching 5e14 m at 120,000 ly.
- **Blueshift** reaches 30 c with full capacity (research 28 §4.3), which divides the drive column by up to 30.
- **How many stars lie within 10 or 40 ly** depends on the seed and density: step 1 counts them (UNVERIFIED; at
  realistic density about 15 within 10 ly, and about 1,100 in the 40 ly linear zone).
- **The clock:** a 1,086-year coast is 1e10 s, 1 % of the UT limit (`TravelSettings.cs:32`). Research 26: the clock
  stays accurate to 2.3e-5 up to 3.4e10 s.

**With the centre elsewhere (FD15).** Neighbours stay about as far apart in KSP as they are near home, because the
linear scale follows the density:

| Layout centre | Star density | k | Linear zone | Typical nearest neighbour | Kerbol from the centre's spot |
|---|---|---|---|---|---|
| home | 0.004 /ly³ | 2.5e12 m/ly | 40 ly | 3.5 ly, 8.7e12 m | 0 |
| a star 1,000 ly from home | about home's | about 2.5e12 m/ly | about 40 ly | 3.5 ly, 8.7e12 m | 1.9e14 m |
| the galactic centre | 0.096 /ly³ | 7.2e12 m/ly | 13.9 ly | 1.2 ly, 8.7e12 m | 3.8e14 m |

A rocket in the linear zone reaches about the same number of stars anywhere; at the galactic centre 10 ly is 7.2e13 m
(about 780 years at 10 km/s).

**The spot.**
- **Direction:** the star's galactic direction from the layout centre, turned into KSP's frame by home's rotation
  (`SkyFrame.Home`, the same rotation home's sky uses; with FD10 every system uses it).
- **Distance:** `F(d)` from the curve, added to the centre's spot (FD3); then the 1e13 m floor from Kerbol.
- **Orbit:** circular about Kerbol in the plane holding the spot and KSP's z axis (or any fixed rule). Its mean anomaly
  at the layout epoch puts the star on its place at that moment.
- **Saved:** `LAYOUT { centre epoch curve k }` in `GalaxyScenario`, doubles as bit patterns, as `Traveller.ToValues`
  writes them. Spots are not saved one by one: they follow from the layout.
- **Placing it:** at each apply of a system, the group's ProxyStar orbit is set to the spot (`Orbit.SetOrbit`), then
  `CBUpdate`, then the children (`BodyReskinner.cs:375`, `ReinitChildOrbits`).
- **When a group empties:** the star is hidden, as today; it is out of `orbitingBodies`, so where it sits does not
  matter.

**Separation (FD6).** Two stars must be at least 3.75e12 m apart with the usual 1.5e12 m SOI (more for wide systems), about
1.5 ly at home's scale; with the density-scaled k the share of stars whose nearest neighbour is closer than that is the
same everywhere: about 5 % for the usual SOI, more for wide systems (a Poisson estimate at the typical spacing; step 1
counts it, UNVERIFIED). Those pairs get the hop (FD6, F5).

**Why a moving centre (compared 2026-12-08).** With the home-centred curve first accepted, the curve's tail squeezes
sideways distances: one light-year is about 2.6e11 m at 1,000 ly from home and 2.6e10 m at the galactic centre (radially
7.9e10 and 7.9e9 m). Typical neighbours (3.5 ly) then sit 9e11 m apart at 1,000 ly, inside each other's SOI, so FD6
refused flights between neighbours beyond about 40 ly (neighbours lying toward or away from home) to 140 ly (lying sideways) from home, for the usual 1.5e12 m SOI, and the central black hole could not be loaded
with any star within about 4,800 ly of it. Options considered:

| Option | Near home | 1,000 ly out | Near the galactic centre | Main cost |
|---|---|---|---|---|
| Home-centred curve (first accepted) | neighbours 8.7e12 m | 9e11 m: refused | 3e10 m: refused | Far travel does not work. |
| 1. Moving centre, moved only when no ship is in the gap | 8.7e12 m | 8.7e12 m after re-centring | 3e12 m at home's scale (8.7e12 m with option 4's scale) | A rocket coasting for centuries near home blocks re-centring everywhere for that long. |
| 2. Home-centred, with a linear bubble around the player | 8.7e12 m | 8.7e12 m inside the bubble | as 1 | Seams: at 1,000 ly the home curve puts on the order of a million other stars' spots inside the bubble's 1e14 m, so they must be pushed out; that is option 1 with extra rules. |
| 3. Fixed spots near home; far destinations placed from the departure star when planned | 8.7e12 m | 8.7e12 m | as 1 | Research 28 §2.3's reasons still hold: positions depend on the route taken, two chains can overlap, and the chain drifts: 286 hops of 3.5 ly put the ship 2.5e15 m out, past `D_max`, so it needs re-centring anyway. |
| 4. (Recommended) Option 1, with ships in the gap carried along and k following the density | 8.7e12 m | 8.7e12 m | 8.7e12 m | Every gap ship's orbit is rewritten at a re-centring (in the save, at a scene change); a ship's distances to stars other than its target change. |

What a ship in the gap sees under option 4: nothing during a flight scene (re-centring happens only at scene changes).
After one, its offset and velocity relative to its target spot are as before, so its arrival is unchanged; only the
other stars around it are placed again. A drifter stays beside the star it left. A ship passing near a star that is
loaded in the other group after a re-centring could be captured by it; the approach guard warns when a carried ship's
path crosses a loaded star's SOI (UNVERIFIED how often; step 4 tests one).

## Code that changes

From research 28 §2.1, with this plan's choices:

| Where | Change |
|---|---|
| `Core/Flight/` (new) | `SpotCurve` (the density scale k), `SpotLayout` (centre, epoch, curve; `SpotOf(star)`, `PositionAt(ut)`, and the inverse: a Kerbol-frame position back to a galactic one), `Recentre` (the new layout and each gap ship's carried state), SOI and separation rules, `SpotQuery` (which spots lie near a point: inverse curve → galactic region → sectors), `Lambert`, `TransferPlanner`, `ApproachRules`. No Unity or KSP references. |
| `Pool/PoolInjector.cs:296-301`, `:680-722` | The placeholder orbit stays at injection. `KeepOnFirstStarOrbit` and `LogStarSeparation` become a check against the layout's spots. |
| `Pool/PoolLayout.cs:43-49`, `:81-94` | The SOI comes from the placement, not from one constant. The `PG_PROXY_DISTANCE` test override is widened to 1e17 m for the probes. |
| `Pool/BodyReskinner.cs:699-718` (`ApplySoi`), `:375`, `:1356-1386` | Per-system SOI; set the star's orbit to the spot before its children; map limits follow the active ship while it is in the gap. |
| `Pool/DormantGroups.cs` | Also wake a group whose star the active ship's patches encounter. |
| `GalaxyScenario.cs` | `LAYOUT`, `FLIGHT` records, `placementVersion`; migration (FD14). |
| `Swap/SystemLoader.cs`, `Swap/SplitLoad.cs`, `Swap/InFlightReskin.cs` | Separation rule (FD6); refuse a load near the active ship (FD7); the kept-group warning (FD8); drives off (FD13). |
| `Swap/ManeuverHelpers.cs`, `UI/Panels/TravelPanel.cs` | "Fly there" and "Drive" cards; "Plan transfer", "Plan correction"; "Load now". |
| `Flight/` (new plugin folder) | `SpotPlacer`, `LayoutRecentre` (FD15: the reload that moves the centre, rewriting gap ships in the save), `ApproachGuard`, `FlightRecords`, `SpotTarget` (a stock target for an unloaded spot, if probe F0.9 passes), `Drives/` (one adapter per drive mod). |
| `Core/Sky/SkyFrame.cs`, `Rendering/SkyRenderer.cs` | FD10 (one frame) and FD11 (loaded stars drawn where they are). Shared with the sky work: see "Order, branches and worktrees". |
| `Core/Travel/TravelSettings.cs:195-206`, `TripPlanner`, `ExitDetector` | Radii against each system's SOI (FD5). |
| `Dev/FlightProbe.cs` (new) | `/fly/...` routes, chained from `AgentBridgeHost` like `TravelProbe`. |

## Steps

Each step ends with a commit and its own checks. Core work is tested with `dotnet test`. In-game work uses the
Almost-Stock instance and the bridge, on copies of `pgtravel` (`pgfly`, `pgflycareer`), never the owner's saves. Drives
use a fresh test install per mod ("Travel-Blueshift" first).

### Step 0: probes
Research 28 §5's probes, plus one:
- **F0.1** distance sweep 2: 1e13, 1e14 and 1e15 m, then 1e16 m and 1 ly;
- **F0.2** life in the gap;
- **F0.3** encounters at range;
- **F0.4** moving a loaded star;
- **F0.5** load on approach, outside and inside the SOI;
- **F0.6** departures;
- **F0.7** sky consistency;
- **F0.8** Blueshift;
- **F0.9 (new) a target for an empty spot.** A custom `ITargetable` carrying the spot's orbit, set with
  `FlightGlobals.fetch.SetVesselTarget`.
  - Measure: the navball target marker, SAS target hold, the map's target and closest-approach markers, and a save and
    reload.
  - Pass: all four work, or the plan falls back to loading the star at planning time and to our own map marker.
- **Dev routes:**
  - `POST /fly/probe/place {group, direction, distance}` moves a loaded star;
  - `GET /fly/probe/camera` dumps the clip planes;
  - `POST /fly/probe/target {spot}` sets the spot target.
- **Test:** `tools/ingame/fly0.py sweep gap encounter move approach depart sky blueshift target`.
- **Owner decisions after step 0:** `D_max` (FD4), and whether the SOI grows with distance to ease aiming (F0.3).

**Built:** not yet. **In game:** not yet.

### Step 1: Core: spots, the curve and the rules
- `SpotCurve` with the default of FD3, its parameters versioned, and the density scale k from the galaxy model's
  density at the centre star. `SpotLayout`: the spots from a centre and an epoch, `PositionAt(ut)`, and the inverse (a
  Kerbol-frame position back to a galactic one).
- `Recentre` (FD15): the new layout, and for each gap ship the state carried with its target or nearest spot, with the
  home region left alone.
- SOI per system (FD5) from a `MaterializeSpec`; the separation check (FD6), telling a squeeze failure (re-centring
  fixes it) from a true too-close pair (the hop).
- `SpotQuery`: spots within a radius of a Kerbol-frame position at a UT (inverse curve, then a galactic region, then
  sectors).
- A `GoldenCheck` sub-command `spots` that reports, for a seed and for three layout centres (home, a star 1,000 ly out,
  the galactic centre):
  - k, the linear zone in ly, and how many stars lie within 10 ly, the linear zone and 400 ly;
  - how many nearest-neighbour pairs break the separation rule (the hop's share, F5);
  - the spot of the test systems L and G, and the farthest spot from Kerbol (must stay within `D_max`).
- **Tests:**
  - the curve is monotonic, continuous at the knee, floor and cap;
  - with the centre at home, the spots equal the home-centred curve inside 40 ly;
  - Kerbol sits at the origin for any centre, and no spot is farther than `D_max`;
  - a spot sits on its direction at the layout epoch; drift matches the circular speed;
  - the inverse map returns the star's galactic position;
  - re-centring keeps each carried ship's offset and velocity relative to its target spot exactly, and moves nothing
    within 1e12 m of Kerbol;
  - the query finds every spot it should, against a brute-force scan;
  - the layout round-trips bit-exactly.

**Built:** not yet.

### Step 2: stars at their spots
- At every apply, the group's star moves to its spot; the SOI per system; the separation and near-the-ship rules in the
  loaders; map limits; dormant groups wake for an encounter.
- The layout saved; old saves migrated with the centre at home (FD14).
- **Re-centring (FD15):** `LayoutRecentre` as a reload: save, compute the new layout, rewrite every gap ship's orbit in
  the save (the active one too), reload with `StartAndFocusVessel`; the loaded stars take their new spots at apply.
- FD10 and FD11 if the owner agrees (the sky part may move to the sky branch; see "Order").
- **In game (`fly2.py`):**
  - L and G load at their spots (position against Core to the double step);
  - vessels landed and in orbit in L move with it (landed height within 10 cm, orbits unchanged relative to the star);
  - a too-close pair is refused with its reason;
  - re-centring by a dev route from home to a star 1,000 ly out and to the galactic centre: Kerbol and its vessels
    unmoved, L's vessels move with L, a gap ship's offset to its target exact, the reload under 4 s;
  - save and reload, F9 (also to a save from before a re-centring) and a main-menu reload keep every star at its spot;
  - a copy of `pgtravel` migrates: its drifters stay put, and L's vessels move with L;
  - P4's `p4step2.py trips` and `p4exit.py round` still pass.

**Built:** not yet. **In game:** not yet.

### Step 3: rocket transfers
- **Core:**
  - `Lambert`: a single-revolution solver about Kerbol, written from the published method (universal variables), with
    tests against textbook cases.
  - `TransferPlanner`:
    - the departure state (planet orbit → its star → Kerbol, chaining `DepartureBurns`);
    - the Kerbol-frame arc to the spot's position at arrival;
    - the ejection burn;
    - the arrival state at the star;
    - presets by departure speed (5, 10 and 20 km/s from Kerbol);
    - game and real time;
    - the UT budget.
  - A correction burn from the ship's state to the spot at arrival.
- **Plugin:**
  - "Fly there" card: distance, presets, "Plan transfer" (nodes as P4's helpers make them), "Plan correction", the
    arrival date, and warnings ("Solar panels give almost nothing out here"; "No link to KSC beyond 1e13 m").
  - The spot target (F0.9) for unloaded stars; a stock target for loaded ones.
- **In game (`fly3.py`):**
  - From an 80 km Kerbin orbit to a loaded star at its spot: stock's prediction after the nodes enters the star's SOI.
    The coast is flown by warp (or a dev route that propagates). Capture at the star.
  - From a planet of L to Kerbol's frame and on to G.
  - A correction after an aim error of half the SOI.

**Built:** not yet. **In game:** not yet.

### Step 4: unloaded destinations
- **Flight records:** written by "Plan transfer" and by the drive card; cleared on arrival or by the player.
- **Load at planning time** when a group is free (FD7); "Load now" otherwise. Both re-centre first when FD15 asks
  for it.
- **The hop** (FD6, if the owner accepts F5): for a destination whose spot lies inside the departure star's SOI after
  re-centring, the "Fly there" card offers "Hop", which runs P4's re-skin trip with the flight's time.
- **Carried ships near a loaded star:** after a re-centring, a gap ship whose path now crosses a loaded star's SOI is
  named in a warning.
- **Kept-group warning** in the galaxy map's load, the Tracking Station and the Travel tab (FD8).
- **Approach guard:**
  - every few seconds for the active ship, every frame inside 10 × the approach radius;
  - lowers time warp so the approach radius is reached at a rate the split load can serve;
  - disengages a drive;
  - runs the load (confirm only when it parks vessels);
  - hands over to stock's SOI clamp.
- **Overshoot** (the ship already inside the SOI radius when the star appears): convert its orbit to the star's frame,
  with the method probe F0.5 shows works.
- **Drifters:** the Tracking Station's list shows "Near Ilos" for Kerbol-frame vessels within 2 × the SOI of a spot.
- **In game (`fly4.py`):**
  - home → unloaded G by rocket: the approach guard slows the warp, G loads, stock's encounter appears, capture;
  - G loaded into the kept group's place mid-flight: the warning names the ship; G loads again on approach;
  - the overshoot case;
  - a drifter listed;
  - save and reload mid-coast;
  - far from home: a drive flight from home to a star 1,000 ly out, then to its nearest neighbour (the planning
    re-centres first, the flight works);
  - a rocket coasting from home to a near star while the layout re-centres far away and back: it still arrives;
  - a too-close pair: "Hop" offered and completed.

**Built:** not yet. **In game:** not yet.

### Step 5: warp drives
- **Detection** at the main menu by type name (`Blueshift.WBIWarpEngine`, then `FNPlugin.Propulsion.AlcubierreDrive`
  and `WarpEngine.USI_ModuleWarpEngine`). Soft: no reference, no copied code, each adapter off after its first
  reflection failure, logged once (P4 step 9 point 1).
- **The adapter reads:**
  - whether the drive is fitted and engaged;
  - its speed in c;
  - its top speed;
  - whether the course is locked.

  Which fields hold these is UNVERIFIED per mod.
- **Drive card:**
  - "Point at target" (the stock or spot target);
  - distance;
  - arrival time at the current and top speed;
  - the drop-out point.
- **The stop at the SOI edge** (FD12); the gate row and the disengage before loads (FD13).
- **Blueshift's zones** are computed once per scene. After an in-flight load, refresh them by reflection if a method
  exists, or accept stale zones until the next scene (F0.8 decides).
- **Saving while engaged:** a save and reload with the drive on and with the course locked keeps the ship. If it does
  not, refuse saving through the mod's actions while engaged.
- **Order:** Blueshift (5a), then KSP Interstellar Extended (5b), then USI (5c). Each sub-step has its own test install.
- **In game (`fly5.py`, on Travel-Blueshift):**
  - LKO → a star at 1e14 m with a locked course at 100,000×: stops at the SOI edge, warp at 1×;
  - star → unloaded star: approach load with the drive engaged;
  - save and reload while engaged;
  - a Jump refused with the drive on, and allowed after "Disengage".

**Built:** not yet. **In game:** not yet.

### Step 6: exit tests
`tools/ingame/flyexit.py`, results in `docs/flying-results.md`.
- **The exit list** at the top.
- **Career:** a rocket flight to a near star in `pgflycareer`. World Firsts per system work as in P4 step 7, and the
  crossing pays the star's flyby record.
- **Repetition:** 10 approach loads in one flight scene (memory as P4 step 8 measures it).
- **Budgets:**
  - the approach guard costs nothing per frame when no spot is near;
  - a `SpotQuery` call under 1 ms on the main thread, or on a worker;
  - the Travel tab costs nothing per frame when nothing changes.
- **Regression:** `p4exit.py`, `p4step2.py trips`, `p5step7c.py`, `dpool.py load map`.

**Built:** not yet. **In game:** not yet.

## Wormholes and anomalies

Later, after this plan and the deep-sky plan's visuals. The trip machinery (`TravelTransaction`) stays underneath; what
is new is objects in the world and rules for using them. These questions decide the design; the defaults are
recommendations.

| # | Question | Recommendation |
|---|---|---|
| W1 | What a wormhole is in KSP | A body in a new slot role (one per group). Singularity draws by body name, and a body gives an SOI to fly into. It needs a `PoolLayout.Version` bump (layout v4, appended slots). A vessel-like object avoids the bump but cannot carry Singularity's look. |
| W2 | Where they appear | Seeded per system, rare: about 1 in 20 systems has one, orbiting its star outside the planets. Home gets one too, which needs a home body added (the same layout bump). |
| W3 | Pairing | Fixed, two-way pairs drawn from the seed, any distance apart. The galaxy map shows known pairs once visited. This replaces today's Jump to anywhere. |
| W4 | How a ship uses one | Fly into its SOI below a set speed and confirm. That runs the Jump transaction to the paired system, arriving outside the other end. |
| W5 | What it costs | Time (today's jump day) and the Δv to reach it. No resource in v1. |
| W6 | Anomalies | Rarer one-way objects (a "rift"), seeded, that send a ship to a random system nearby and are gone after use. Or none in v1. |
| W7 | Cruise | Kept behind a setting ("Allow cruise", off by default), since flying covers the same ground. Or retired. |

## Shared with the deep-sky plan

`docs/deep-sky-plan.md` provides (checked against it, 2026-12-08):
- **Singularity support** for black-hole stars (its step 4): lensing at true size, no accretion disc unless its Q3
  setting is on. It is also the look of wormholes (its step 6), using Singularity's `wormholeTarget` pairs, which are
  visual only; since the far mouth is usually in a system that is not loaded, the near mouth shows the destination's
  sky. Singularity can be attached to and removed from a body at runtime by reflection (read from its code; untested,
  its probe D0.1), so W1's wormhole body can take the look when its system loads. If W1 ends up hosting mouths on pool
  slots, its step 6 attaches to them the same way.
- **The sky's drawing of stars and nebulae.** FD10 (one frame for every system) and FD11 (loaded stars and the
  destination drawn where they are) change the same renderer. They are built on the sky branch (see "Order"); the
  deep-sky plan's sky is built from each system's galaxy position, so FD10 changes only the frame it is turned by.
- **Nebula regions,** if it makes them destinations: this plan's spots and flight work for a star inside a nebula as
  for any star. A destination with no star is not supported here.
- **The central black hole** (deep-sky plan, "Central black hole", owner 2026-12-08). It needs from this plan:
  - an ordinary spot from the layout: 3.7e14 m from Kerbol with the layout centred at home (57 KSP days at 1 c, 12 s
    at full warp), 3.8e14 m when the layout is centred on it;
  - an FD5 exception: a 5e13 m SOI, never above 0.4 × its spot distance. That needs its spot at least 1.25e14 m out,
    so `D_max` of at least about 3.4e14 m. With the 1e14 m fallback its spot is about 4.5e13 m, its SOI clamps to
    1.8e13 m, and S2's orbit (apoapsis 2.56e13 m) no longer fits;
  - FD6 applied to it: with the layout centred there (k = 7.2e12 m/ly), its 5e13 m SOI needs 1.25e14 m of separation,
    which the curve reaches at about 49 ly. A star within about 49 ly of the black hole cannot be loaded with it;
    flights from there use the hop (F5). Farther stars fly in normally;
  - a guaranteed wormhole pair if W3 replaces Jump (its question C6).

  It also found that the first, home-centred curve put neighbouring far stars' spots closer together than their SOIs
  (one light-year about 2.6e10 m sideways near the centre's distance), so FD6 refused most flights between neighbours
  far from home and the centre could not be loaded with any star within about 4,800 ly. FD3's moving centre (FD15)
  settles this; see "Star spots", "Why a moving centre".

This plan provides the deep-sky plan:
- spots (where a wormhole's system or a black hole sits in Kerbol's space);
- flight records;
- the approach load.

## Order, branches and worktrees

1. **P4 step 8** finishes (running now), then `p4-travel` merges into `main` with the owner's confirmation.
2. **`flying` branch from `main`.** Step 0 needs KSP, after step 8.
3. **Core work can start before the merge** in its own worktree: step 1, and step 3's Lambert solver and transfer
   planner. It adds a new `Core/Flight/` folder that nothing else touches.
4. **The sky work** (`sky-nebulae-off`, then the deep-sky plan) runs in its own worktree. Shared files, each merged by
   hand when both change them:
   - `Rendering/SkyRenderer.cs` and `Core/Sky/SkyFrame.cs` (FD10, FD11);
   - `AgentBridgeHost.cs`'s dispatch chain (both add dev routes);
   - `GalaxyScenario.cs` (this plan adds nodes);
   - `GalaxyMap/` if the deep-sky plan's volumetric map shows ships.

   Recommendation: the nebula branch merges first, and FD10 and FD11 are built on the sky branch, so one branch owns
   the renderer.
5. **One KSP at a time.**
   - The Almost-Stock `GameData/ProceduralGalaxies` is a symlink to the main checkout's `GameData`. A worktree build
     goes into that worktree's own `GameData` and is not seen by KSP.
   - To test a worktree in game: take the KSP lock, close KSP, point the symlink at the worktree's `GameData`, and test.
     Then point it back and write in the lock file which branch was deployed.
   - Builds and Core tests run in parallel; in-game runs take turns.

## Test strategy

- **Core** (`dotnet test`, .NET and Mono):
  - the curve, the layout and re-centring, SOI and separation rules, the spot query (against brute force);
  - Lambert (textbook cases, and agreement with propagation to 1 m over 1e13 m);
  - the transfer planner (departure chains against P4's `DepartureBurns`), the correction burn, the approach rules.
- **In game:** one script per step (`fly0.py` … `fly5.py`, `flyexit.py`) in the style of `p4step2.py`: a results JSON
  and screenshots in `test-output/flying/<step>-<date>/`, dev routes from `Dev/FlightProbe.cs`.
- **Each flight check reads:**
  - the ship's frame and REF;
  - its distance to the spot against Core;
  - the patches stock predicts;
  - the time-warp rate at the SOI;
  - the group loads;
  - the ledger;
  - exceptions and PQS restarts in `KSP.log`.
- **Long coasts** are flown at 100,000×. A dev route that propagates the ship on rails to a UT stands in for the
  hours-long ones; one real-time coast at 1e13 m (about 2.8 hours) runs once, unattended.
- **Not automatable:** flying burns by hand (the owner's playtest); docking in the gap.
- KSP is never built into while it runs. The owner is asked before a running instance is restarted.

## Owner questions

| # | Question | Recommendation |
|---|---|---|
| F1 | Squeeze curve (FD3, FD15) | **Superseded 2026-12-08; the new rule below accepted by the owner the same day.** Owner asked whether stars should be generated further apart to make travel harder: no, the generator's density already matches the real solar neighbourhood (about 0.0045 stars/ly³ at home, nearest neighbour about 3.5 ly; Proxima is 4.2 ly), and with density scaling the KSP gap between neighbours stays about 8.7e12 m whatever the real spacing. Difficulty is tuned by that gap (a setting, up to the 1e14 m to-scale limit), drives and the hop cost, after step 3 is flown. The owner first accepted 2.5e12 m/ly to 40 ly, floor 1e13 m, squeezed beyond, centred on home; far from home that refuses flights between neighbours. Now recommended: the same curve centred on a layout centre that follows the player (re-centred at a scene change, ships in the gap carried with their target), with the linear scale growing with the local star density (2.5e12 m/ly at home, 7.2e12 at the galactic centre), so neighbours are about 8.7e12 m apart anywhere. Rockets still reach stars within about 20 ly of home (up to 14 real hours at 10 km/s); drives everything (at most 72 KSP days at 1 c). |
| F2 | `D_max` (FD4) | **Changed 2026-12-08 with F1; accepted by the owner.** 1e15 m if probes F0.1 and F0.3 pass, else 1e14 m, as accepted; the curve now stops at `D_max` / 2 so that no spot passes `D_max` wherever the centre is. The central black hole needs at least about 3.4e14 m. |
| F3 | One sky frame for every system (FD10) | Yes. Without it, from any generated system the stars' bodies are not where the sky shows them. Every system's ecliptic then sits at 60.2° to the galaxy, as home's does. |
| F4 | Load on approach (FD7) | Automatic; a confirm only when it parks vessels. |
| F5 | Too-close pairs (FD6) | **Changed 2026-12-08 with F1; accepted by the owner.** A pair too close only because both are far from the centre re-centres instead. A true too-close pair (about 5 % of stars' nearest neighbours with the usual SOI; step 1 counts it) is refused loading together with the reason, and the Travel tab offers "Hop": P4's re-skin trip with the time the flight would take. |
| F6 | The Travel tab | "Fly there" and "Drive" come first; Cruise and Jump below until re-themed. |
| F7 | Drives and Cruise (P4's O19b) | A drive does not change Cruise's speed: with a drive, you fly. |
| F8 | A drive's cost (P4's O19c) | Only the drive mod's own resources, burned while flying. Nothing extra per light-year. |
| F9 | Long rocket coasts and the clock | Show the arrival date and the share of the UT limit; warn past 1e11 s. Do not refuse. |
| F10 | Old saves (FD14) | Migrate on load: loaded stars move to their spots, with their vessels. |
| W1–W7 | Wormholes and anomalies | See that section. They can wait until after step 6. |

## Later: past the distance limit (owner, 2026-12-08)
The squeeze exists because KSP stores positions as metres from Kerbol, the root of its body tree, and they coarsen with
distance (about 12 cm at 1e15 m, 2 m at one light-year, tens of km at the galactic centre). The owner wants to know
whether the whole galaxy can be flown at its real scale. Three ways, cheapest first:
1. **Patch where precision is lost.** Research 28 found the far-from-Kerbol errors in three places (where vessels are
   placed at scene start, ships parked in the gap, stock code reading far float positions), not in physics near a ship,
   which stock re-anchors on the nearest body. Small patches like `StockFixes/FarVesselPressure.cs` might push the
   usable limit to 1e16 m or beyond. It cannot reach the whole galaxy: at 1e21 m the spacing is about 130 km.
2. **A root that moves.** Either the current system's star becomes the root at a scene change, or a placeholder root
   is added at startup (Infinite Discoveries' galaxy mode makes Kerbol orbit a new root through Kopernicus, research 09
   §3.8) and moved by rewriting its children's orbits. Stock assumes the root is Kerbol at index 0 in many places (sun
   light, home, KSC, R&D, comets, the reverse chain, mods such as USI's drive), and vessel saves reference bodies by
   index. No mod is known to change the root at runtime. This is the only way to the whole galaxy at real scale.
3. **Keep the squeeze** and tune the gap (F1).

At real scale only drives and wormholes cross between stars (rockets would take about 100 000 years to the nearest), and
the clock becomes realistic (3.5 game years for 3.5 ly at light speed). The squeezed layout would stay as a setting.

**Status:** research and experiments started 2026-12-08, in parallel with this plan, each on its own install copy (the
owner allows up to three KSPs at once). Findings go to `docs/research/29-full-scale-galaxy.md`. Nothing here changes
the steps above until the experiments report.

## Not in this plan

- Swapping a system in flight near the active ship (the split load stays the only in-flight load, and only away from
  the spot).
- More than two generated systems in KSP at once.
- More than one layout centre at a time (activity far from the centre is squeezed until the player goes there).
- Ships in the background triggering loads (FD9).
- A destination with no star (deep space, a nebula's middle).
- Relativity, fuel per light-year, crew needs over centuries.
- Showing ships in flight on the galaxy map (open since P5).
- The visuals of black holes, nebulae, wormholes and the volumetric galaxy map (the deep-sky plan).

## For the other docs, later

- **`docs/p4-plan.md`:**
  - step 9 (warp drives) moves here as step 5;
  - O19a–c are answered by F7 and F8, and O19d is decided ("allowed, no notice, flight time only");
  - step 3's open item on escaped vessels points to "Drifters" here.
- **`docs/how-it-works.md`:**
  - travel gains "flying between stars": spots, the squeeze curve and its moving centre, approach loads, drives;
  - the "Not built" list and the pending decisions take F1–F10 and W1–W7;
  - the known limits gain "background ships do not trigger loads" and the spot drift.
- **`docs/HANDOFF.md`:**
  - the phase table gains this plan after P4;
  - travel's numbers gain the curve and `D_max` once decided.
