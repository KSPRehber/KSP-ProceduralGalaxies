# P5 results: the generated sky, the galaxy map and our own shaders (2026-12-03)

Plan and per-step results: `docs/p5-plan.md` (each step's "Done" section). Research: 18 (sky and cameras), 19 (galaxy
map), 20 (planet visuals and the shader toolchain). All in-game tests ran on the Almost-Stock test install through the
KSP Agent Bridge, on Direct3D 11 under Proton unless noted. Test scripts are in `tools/ingame/`.

**Exit criteria (step 10):**
- **The sky in every scene, across 50 systems, after a reload, and picking in it:** met.
- **The galaxy map in three scenes, zoom and pick stress, its exit paths, 20 open and close cycles:** met, except two
  exit paths that need a real keyboard (Escape and Alt+G) and are left to the owner.
- **The bundles on D3D11 and OpenGL:** met. Metal has not been tested; it waits for the owner's Mac.
- **Screenshots of every kind for the taste review:** done (73 close-ups, below).
- **Budgets:** met (table below).

## What P5 built
- **The sky** (steps 2–4):
  - the generated galaxy replaces stock's skybox, seen from the system you are in;
  - a far tier (a baked cubemap) and a near tier (about 2 800 stars, nebula sprites, constellation lines);
  - built on a worker, uploaded within the frame budget;
  - selection in the sky.
- **The galaxy map** (steps 5–6d):
  - our own camera from the whole galaxy down to a planet filling the view;
  - stand-in stars, resolved stars, deep-sky objects;
  - region labels and constellations;
  - navigation (select, destination);
  - systems drawn in KSP's style: icons, orbit lines, textured globes;
  - hand-offs with KSP's map view, matching direction and roll.
- **Owner requests during P5:**
  - **6b:** lock-on and flying into systems;
  - **6c:** KSP-style planets;
  - **6d:** planet hand-off and roll;
  - **7b:** sharper textures close up;
  - **7c:** loading a system into KSP from the map, without travelling, plus the fixes from the owner's playtests.
- **Planet visuals** (steps 1, 7–9):
  - ground detail by kind;
  - rings (with our ring shader, also on the galaxy map);
  - rocks (scatter);
  - lava glow from afar and close up.
- **Our own shaders:** 15, in one bundle per platform, built locally with Unity 2019.4.18f1.

## The sky (`p5step10sky.py`, `p5step4.py`)
- **50 materialized systems in a row** (the first 50 with planets in sector 420.0.0, pgrings save):
  - 50 of 50 skies ready;
  - build on the worker 3.1 s mean, 4.2 s worst;
  - in place 4.7 s at most after the system was applied;
  - largest main-thread upload frame 1.88 ms (budget 2 ms).
- **Memory, after a GC every 10 systems:**
  - Unity's allocation stayed at 2.21 GB throughout;
  - Mono's used heap rose from 1 265 MB to 1 429 MB over the first 30 systems, then stayed within 1 MB for the last
    20: caches filling, not a leak.
- **After a reload:** the home sky was ready (2 799 stars), and so was the loaded system's.
- **Selection:** a click in the sky picked a star.
- **Every scene** (`p5step4.py`, re-run as a regression):
  - **Tracking Station:** home and foreign skies.
  - **Space Center:** frame times match stock (sky on: p50 6.96 ms, p95 7.43 ms; stock: 6.95 and 7.55). One 283 ms frame
    in the sky-on sample lifts its mean.
  - **Flight:** 6.95 ms mean.
  - **Map view.**

## The galaxy map (`p5step5.py`, re-run; `p5step7c.py`, `p5step7c2.py`; `p5step6*.py`)
- **Zoom sweep**, from 120 000 ly down to 0.01 ly in the Tracking Station: frame time 6.9–7.4 ms mean at every width
  (the 144 Hz cap is 6.94 ms), p95 at most 11.7 ms.
  - With 254 248 resolved stars, 7.38 ms mean: about 0.4 ms over the cap, well inside the 4 ms map budget.
  - Our largest upload frame was 1.5 ms.
  - Single spikes of 90–130 ms came with the first galaxy-image upload and sector loads, as in step 5.
- **Picking against brute force:**
  - 100 of 100 tilted and 100 of 100 top-down;
  - 50 of 50 at the rim, where a pick costs 0.05 ms against 0.09 ms brute force;
  - 50 of 50 near the core, 0.61 ms against 3.8 ms.
- **Scenes:**
  - **Tracking Station:** open and closed.
  - **Space Center:** the world cameras are suspended while open.
  - **Flight:** it leaves stock map view and returns to it; 10.1 ms mean with the map open in flight, below the frame time
    with it closed (step 5).
- **Exit paths checked:**
  - the Close action;
  - a scene change, which leaves no lock behind;
  - the hand-off back into KSP's map, from a star and from a planet;
  - loading a system.

  Escape and Alt+G need a real keyboard and are left to the owner.
- **Memory:** 20 open and close cycles moved Mono by +2.4 MB and Unity by −0.1 MB.
- **Hand-offs** (step 6d): view direction and screen up matched within 0.05° in the Tracking Station, at Kerbin, at a
  planet of the current system and in flight.
- **Loading a system from the map** (step 7c):
  - a double-click loads in about 0.6 s;
  - Show on map loads, asking first when vessels would be parked;
  - the parked vessels come back when their system is loaded again;
  - in flight inside the loaded system it refuses and says why.

## Planet visuals
- **Rings** (`p5step7.py`):
  - seen from four sides, at the limb, in flight through the ring plane and 5 km above it, in flight map view and on
    the galaxy map;
  - one draw call and a 512 × 1 profile per ringed planet;
  - `GoldenCheck --validate`: 100 000 systems, 0 problems.
- **Sharper textures close up** (`p5step7b.py`):
  - in KSP, a 4096-wide colour map in about 1–1.5 s after a body fills the view;
  - on the galaxy map, 2048 then 4096 wide in about 1 s;
  - dropped when the body shrinks;
  - one body at a time, about 11 MB.
- **Scatter** (`p5step8.py`):
  - 152 max-level quads and 1 565 rocks around a rover;
  - frame time 6.94 ms with scatter on and off;
  - live toggles: off 0 rocks, factor 0.5 gives 799, back to 1 gives exactly 1 565;
  - one draw per visible quad with rocks, against stock's 300–600 for one or two scatter types.
- **Lava glow** (`p5step9.py`):
  - the night side glows from afar;
  - the ground glows at midnight;
  - the two hand over between 20 and 250 km;
  - frame time unchanged on the ground.
- **Landed round trip** (`landed_reload.py`, P3's regression test, with scatter on): PASS.

## Bundles
- **Direct3D 11** (the default under Proton): every test above.
- **OpenGL** (`-force-glcore`):
  - the log says "pgshaders-windows.unity3d on OpenGLCore: 15 supported";
  - screenshots show the rings with our shader, the galaxy image, the resolved star field and a system view;
  - no exceptions or shader errors;
  - 7.03 ms mean frame time.
- **Metal:** not tested. The macOS bundle ships built but unchecked until the owner's Mac is ready.

## Budgets

| Budget | Target | Measured | |
|---|---|---|---|
| Sky, GPU and main thread per frame | ≤ 1 ms GPU, ≤ 0.3 ms CPU | Frame time with the sky equals stock's at the 144 Hz cap (Space Center p50 6.96 against 6.95 ms; flight 6.95 ms). Not separated further. | met at the cap |
| Sky, far tier | ≤ 17 MB | 16.8 MB per view (step 4) | met |
| Sky, near tier | ≤ 5 MB | about 0.5 MB (step 4) | met |
| Sky, a new system's | in place within seconds, no frame over 2 ms of upload | ≤ 4.7 s; worst upload frame 1.88 ms over 50 systems | met |
| Map, GPU at 250 k stars | ≤ 4 ms | +0.4 ms over the cap at 254 k stars | met |
| Map, main thread | ≤ 2 ms per frame | uploads ≤ 1.5 ms per frame; picks ≤ 0.93 ms | met |
| Map, memory | ≤ 64 MB while open, freed on close | photometry cache capped at 48 MB (step 5); 20 cycles +2.4 MB | met |
| Planets, ground detail and rings | no texture memory beyond their profiles | donor materials shared (step 1); a ring adds a 2 KB profile | met |
| Planets, scatter | within stock's cost at the same density | ≤ 152 draws near a rover against stock's 300–600; no frame-time change | met |

The 4096 close-ups (step 7b, an owner request after the budgets were set) add about 11 MB for one body at a time.

## For the owner's taste review
- **Close-ups of every body** in five systems that together hold every kind, in `tools/ingame/out/p5review/`. This
  folder is local and git-ignored. Contact sheets: `sheet-71.png`, `sheet-31.png`, `sheet-133.png`, `sheet-373.png`,
  `sheet-144.png`; the list with roles is in `p5step10visuals.json`. The five systems:
  - PG 420.0.0-71: rocky, ice, moons, icy moons, a gas giant with icy bands, an ice giant with ringlets, mini-Neptunes;
  - -31: a lava world and a binary star;
  - -133: an ocean world;
  - -373: a hot Jupiter around a brown dwarf, its generated rings dropped by the mapper (owner default);
  - -144: a gas giant with banded rings.
- **Notes from the review shots:**
  - every mini-Neptune is the same blue banded ball;
  - rocks are as sparse as stock's Mun boulders and read as dark specks from a distance;
  - rings are lit brighter than physics would give at the 1° star elevation KSP's untilted bodies allow;
  - lava channels cover 1–5 % of a lava world, so from orbit little glows;
  - the generated night sky is brighter than stock's at the same fade (step 4);
  - orbit line colours, map stand-in density and nebula sprite size and brightness.
- These are taste values in Core (`ScatterRules`, `RingLook`, `GiantLook`, `TerrainField` colours) and the shaders. The
  owner decided that tuning comes after P5, in the looks phase.

## Not checked, or open
- **By hand, needing a real keyboard or mouse:** Escape and Alt+G on the galaxy map, and the scroll-wheel hand-off. The
  owner used the wheel hand-off during playtests, so it has been exercised, but not under a test.
- **Metal** (the owner's Mac).
- **TUFX, Scatterer and DOE** together with the sky and our overlays: no test install with them yet. The looks phase
  plans fresh installs per visual mod.
- **The ring's shadow on the planet** (step 7): with the star near the ring plane it would be a thin line.
- **Probe E3**, stock scatter's own cost on a stock body, was not run separately; the comparison above uses research
  20's numbers.
- **Owner decisions, unchanged:** the looks phase (taste pass, more terrain and planet types, EVE, Blackrack's clouds
  and Scatterer through generated per-planet settings) comes between P5 and P4 (travel).

## How to rerun
1. Build with the dev routes (`PGAgentBridge=true` in the git-ignored `ProceduralGalaxies.csproj.user`), install the KSP
   Agent Bridge, and never build while KSP runs. Rebuild the shader bundles only after changing `unity/PGShaders`, with
   KSP closed.
2. Set `KAB_KSP_DIR` and `KAB_COMPAT_DATA`. Output goes to `tools/ingame/out/` or `PG_TEST_OUT`.
3. The planet-visual tests use their own save, `pgrings` (a copy of `pgtest`), so `pgtest` and its vessels stay as
   they are. Scripts:
   - `p5step10sky.py`: 50 systems, reload, sky pick (pgrings);
   - `p5step10visuals.py`: the review close-ups (pgrings);
   - `p5step4.py`: sky scenes (pgtest). It ends with another system loaded: load PG 420.0.0-136 again afterwards;
   - `p5step5.py`: the map (pgtest);
   - `p5step6.py`, `p5step6b.py`, `p5step6d.py`: navigation and hand-offs;
   - `p5step7.py`, `p5step7b.py`, `p5step7c.py`, `p5step7c2.py`, `p5step7fix.py`: rings, close-ups, loading,
     playtest fixes (pgrings);
   - `p5step8.py` (scatter) and `p5step9.py` (lava glow), both in pgrings;
   - `landed_reload.py`;
   - `launch_args.py -force-glcore`: KSP on OpenGL.
4. Dev routes added in P5 (besides those in the plan's step sections):
   - `/p5/*` (sky, cameras, frame times);
   - `/gmap*` and `/nav`;
   - `/rings`, `/map-camera`, `/flight-camera`, `/orbits`, `/scatter`, `/glow`, `/glow-spot`;
   - `inclinationDeg` and `meanAnomalyDeg` on `/orbit-planet-slot`.
