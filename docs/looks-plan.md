# Looks phase plan: taste, variety and visual mods (between P5 and P4)

> **Status (2026-12-03): draft.** Written after P5 closed (`docs/p5-results.md`). Research 21 (EVE Redux), 22
> (Scatterer) and 23 (volumetric clouds) are in progress; the visual-mod sections below are filled in from them.

## Owner decisions so far (2026-12-03)
- A looks phase comes between P5 and P4 (travel). It covers:
  - the taste pass over P3 and P5 values;
  - more terrain and planet types ("add more variations before travel");
  - EVE Redux, blackrack's volumetric clouds and Scatterer, through generated per-planet settings.
- Parallax Continued cannot run alongside the mod: it needs Kopernicus.
- Fresh test installs, one per visual mod ("there are a lot of installs, best is to setup new ones").
- Blackrack's volumetric clouds is a paid release: it needs the owner's copy.

## A. Taste pass (owner-led)

The values are constants in Core and the shaders. Notes collected so far:
- **From P3:**
  - palettes, relief and crater density;
  - sky and water colours;
  - band contrast;
  - star colour strength;
  - thick atmospheres (some ocean worlds reach 1 100–3 400 kPa).
- **From P5:**
  - the generated night sky is brighter than stock's at the same fade;
  - orbit line colours;
  - map stand-in density, and nebula sprite size and brightness;
  - ring lighting, brightened on purpose because KSP's untilted bodies keep the star within about 1° of the ring
    plane;
  - rock density and size (`ScatterRules`): as sparse as stock's Mun boulders;
  - lava glow coverage (1–5 % of a lava world);
  - mini-Neptunes all look alike (see B1).
- **Review material:** `tools/ingame/out/p5review/` (73 close-ups, contact sheets) and the step screenshots.

**Method:** a "taste board". For each item, two or three variants are rendered side by side in game (the same body
and view), and the owner picks one. A dev route sets a variant at runtime without a rebuild where the value allows it
(colours, densities, brightness). Rebuild-only values (terrain shape) get one test system per variant.

## B. Variety

### B1. Giants (Core `GiantLook`; scaled textures only, no golden change)
- **Gas giants by temperature, after Sudarsky's classes:**
  - **I:** ammonia clouds, under 150 K: cream and brown bands (today's palettes);
  - **II:** water clouds, 150–350 K: bright white with faint bands;
  - **III:** cloudless, 350–800 K: azure, nearly featureless;
  - **IV:** alkali metals, 900–1 400 K: dark brown to purple;
  - **V:** silicate clouds, above 1 400 K: dark grey-red, with a night-side glow that reuses the lava glow's far
    overlay.

  Hot Jupiters fall in IV and V.
- **Ice giants and mini-Neptunes:** several colour families picked per body (deep blue, pale cyan, teal, violet haze,
  grey-green). Band strength varies from hazy and featureless to strongly banded, and dark storm spots are added.
  Today all warm mini-Neptunes share one deep-blue palette with ±6 % hue.
- **Every giant:**
  - band frequency and turbulence over a wider range;
  - storms that vary in size and colour;
  - optional polar hoods.

**B1 done (2026-12-03), before owner review of this plan (low risk, scaled looks only).**
- `GiantLook.ClassOf` sorts giants by temperature: Sudarsky's classes for gas giants, hot Jupiters and warm
  mini-Neptunes; ice-giant families for ice giants and mini-Neptunes under 150 K.
- **Palettes:**
  - ammonia: cream and brown, pale gold, orange and rust;
  - water: white, ivory;
  - cloudless: azure, slate;
  - alkali: dark brown-purple;
  - silicate: dark grey-red;
  - ice giants: deep blue, pale cyan, teal, violet haze, grey-green.
- A haze draw weakens the bands (cloudless giants barely show any).
- The new draws are appended after the old ones, and texture and sky colour share one draw function.
- The rim now matches the bands (`GiantLook.SkyColor`). That is mapped data, so `KspMapper.Version` 4: golden mapper
  digests regenerated for the 141 systems with giants, generation digests unchanged, golden OK under .NET and Mono,
  `--validate` 0 problems.
- **Calibration** (400 systems in sector 420.0.0):
  - gas giants and hot Jupiters are all cold here (30–181 K, around dim or dead stars), so they stay ammonia giants;
  - mini-Neptunes run from 200 to 1 900 K, so they now come in every class;
  - ice giants are cold.
- **In game:** 14 giants in three systems now show dark red-brown, azure, deep blue, white, ivory, teal and cyan, each
  with a matching rim. Before, every warm mini-Neptune was the same blue.
- The silicate night-side glow is not built yet; no system near home has a giant that hot.

### B2. Solid surface styles (Core `SurfaceGenerator`; bumps `SurfaceGenerator.Version`, golden surfaces regenerated)

A style per body, chosen from its kind, temperature and a draw. Each style sets its own palette, relief, accent pattern
and biome names:
- **Rocky:**
  - basalt grey (today's);
  - iron-red (Mars-like) with darker maria;
  - desert (pale sand, low relief, dune-coloured accents);
  - carbon (very dark, low albedo);
  - sulfur-volcanic (Io-like: yellow and orange plains, dark calderas, a hot spot glow).
- **Ice:**
  - water ice with lineae (today's);
  - nitrogen plains with tholin-red uplands (Pluto-like);
  - tiger-stripe fractures near one pole (Enceladus-like).
- **Ocean:**
  - temperate (today's);
  - an eyeball world when tidally locked: open sea under the star, ice sheets toward the night side;
  - a shallow archipelago world.
- **Moons:** grey cratered (today's), dark captured-rock moons, and bright young icy moons.

### B3. Terrain features (Core `TerrainField`; `SurfaceGenerator.Version`)
- Rift valleys and canyon systems (a few long, branching troughs).
- Shield volcanoes with summit calderas (on volcanic styles).
- Large impact basins with ring mountains (on old, airless bodies).
- Each can bring a biome: "Canyons", "Volcanoes" or "Basins". New biome categories change `BiomeMask` and science;
  `KspValidator` and the landed tests must still pass.

### B4. Clouds without any visual mod (optional)
A single generated cloud layer on the scaled body (our own shader, like the glow overlay), for planets with air when
EVE is not installed. Owner decision: build it, or leave clouds to EVE only.

## C. Visual mods (from research 21–23; to be filled in)
- **EVE Redux** (clouds, city lights). See `docs/research/21-eve-redux.md`.
- **Scatterer** (atmosphere scattering, oceans). See `docs/research/22-scatterer.md`.
- **Blackrack's volumetric clouds.** See `docs/research/23-volumetric-clouds.md`.
- **Common shape:**
  - Core turns a planet into a neutral description: cloud cover and colour, atmosphere scale heights and colours,
    ocean colour.
  - The plugin turns that description into each mod's settings when a system loads. Each mod is a soft dependency,
    reached by reflection, and the mod keeps working without any of them.

## D. Test installs
- Fresh copies of the Almost-Stock install, one per visual mod: "Looks-EVE", "Looks-Scatterer", "Looks-Volumetric"
  (with the owner's files), each with the mod's own dependencies only.
- **Owner check:** disk space. Each copy is the size of the Almost-Stock install.
- The bridge (`kab`) addresses each by `KAB_KSP_DIR`.

## E. Steps (proposed order)
0. Research 21–23 written. Owner review of this plan. Test installs set up.
1. B1, giants: Core palettes and features, with tests; review shots of every class.
2. B2, solid styles: Core, tests, golden; review shots.
3. B3, terrain features: Core, tests, golden; landed round trips.
4. The taste board, and the owner's pass (A).
5. EVE Redux integration (C).
6. Scatterer integration (C).
7. Volumetric clouds (C), on the owner's install.
8. Exit tests and `docs/looks-results.md`.

## Not in this phase
- Travel (P4).
- Parallax (it needs Kopernicus).
- Replacing stock terrain or scaled shaders.
