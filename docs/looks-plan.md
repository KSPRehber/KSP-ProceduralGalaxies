# Looks phase plan: taste, variety and visual mods (between P5 and P4)

> **Status (2026-12-03): draft for owner review.** Written after P5 closed (`docs/p5-results.md`), with research 21
> (EVE Redux), 22 (Scatterer) and 23 (volumetric clouds). B1 is done.

## Owner decisions so far (2026-12-03)
- A looks phase comes between P5 and P4 (travel). It covers:
  - the taste pass over P3 and P5 values;
  - more terrain and planet types ("add more variations before travel");
  - EVE Redux, blackrack's volumetric clouds and Scatterer, through generated per-planet settings.
- Parallax Continued cannot run alongside the mod: it needs Kopernicus.
- Fresh test installs, one per visual mod ("there are a lot of installs, best is to setup new ones").
- Blackrack's volumetric clouds is a paid release: it needs the owner's copy.

**Owner decisions (2026-12-03, on the draft):**
- **Order:** solid planet styles (B2) next, then terrain features (B3), then the visual mods.
- **Test installs:** create them and download EVE Redux and Scatterer from their GitHub releases.
- **Own clouds:** yes. The mod gets its own simple cloud layer (B4) for players without EVE; EVE replaces it when
  installed.
- **Volumetric clouds:** the owner's copy is Release 5 (`layerRaymarchedVolumeV5`).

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

**B2 in Core and the plugin (2026-12-03); in-game check waits for a KSP restart.**
- `SurfaceGenerator.Version` 2. Every body draws a style (`SurfaceStyle`, stored in `SurfaceSpec.Style` and the save's
  `SURFACE` node). Classic is the old look; a Classic body at version 2 is the version 1 surface exactly (test).
- **Styles and where they occur** (720 candidate bodies around sector 420.0.0):
  - rocky: Classic 64, iron-red 26, carbon 13, sulfur 10 (only above 500 K), desert 7 (only with air);
  - moons: Classic 70, dark rubble 31, sulfur 12, carbon 7;
  - ice: Classic 74, nitrogen 29 (only under 60 K), tiger stripes 17;
  - icy moons: Classic 64, tiger stripes 38, nitrogen 18;
  - ocean: Classic 82, archipelago 38 (sea over 85–93 % of the world);
  - lava: Classic only.
- Each style sets its palette, accent pattern and biome names ("Red Plains", "Dune Seas", "Rocky Uplands", "Sulfur
  Plains", "Paterae", "Nitrogen Plains", "Tholin Uplands", "Rubble Fields"). Desert has 0.55× relief and half the
  craters; sulfur 0.15× the craters; dark rubble 1.4× relief and more, deeper craters. Rocks: few on deserts, dark
  rocks on carbon, rubble and sulfur worlds.
- Sulfur calderas glow faintly at night (about 1 % of the surface), through the lava glow's overlays
  (`SurfaceSpec.Glows`).
- **Landed vessels keep their ground.** A stored surface keeps its version (version 1 stays valid and Classic). A
  system with vessels parked on it is generated again at the version it was parked on: the parked store records it
  (`PARKED/SYSTEM/surfaceVersion`; systems parked before this read as 1), see `Persistence/SurfacePins`. The galaxy
  map draws such systems at that version too.
- Golden: surface digests regenerated (style and glow now in the digest); 133 mapper digests moved with the new
  heights (altitude thresholds follow the highest peak); generation digests unchanged. Golden OK under .NET and Mono;
  `--validate` 100 000 systems, 0 problems.
- Not done: the eyeball world (needs the star's direction in the body frame of a tidally locked KSP body), and a
  "Tiger Stripes" biome (icy bodies have no polar biome to rename).
- Previews without KSP: `TerrainPreview <out> --per-kind 12 --per-style 4`.

### B3. Terrain features (Core `TerrainField`; `SurfaceGenerator.Version`)
- Rift valleys and canyon systems (a few long, branching troughs).
- Shield volcanoes with summit calderas (on volcanic styles).
- Large impact basins with ring mountains (on old, airless bodies).
- Each can bring a biome: "Canyons", "Volcanoes" or "Basins". New biome categories change `BiomeMask` and science;
  `KspValidator` and the landed tests must still pass.

**B3 in Core and the plugin (2026-12-03), in the same terrain version as B2 (2), which no save holds yet;
in-game check waits for a KSP restart.**
- `SurfaceFeatures` on the spec stores only counts and base sizes; `TerrainField` places each feature from the surface
  seed (stream 20). The save's `SURFACE` node gets a `FEATURES` node; surfaces without one have none.
- **Shapes:**
  - shield volcano: a dome (1 − s²)^1.5, 0.05–0.12 rad across (0.6× on sulfur worlds), about twice the body's relief
    tall, with a flat-floored summit caldera; darker basalt flanks; the calderas of lava and sulfur worlds glow;
  - impact basin: 0.25–0.5 rad, a smooth floor (old relief half buried, darker like maria), an outer ring and a lower
    inner ring;
  - canyon system: a great-circle trough 0.6–1.4 rad long and 0.03–0.07 rad wide with a flat floor, gently wiggling,
    plus 2–4 narrower branches; where troughs meet the deeper wins.
- **Where:** volcanoes on lava, sulfur, iron-red, some desert and rocky worlds, and as islands on archipelagos; basins
  only under 1 kPa of air on old surfaces (none on sulfur, lava, desert or ocean worlds); canyons on rocky worlds and
  as "Rifts" on icy ones. Around sector 420.0.0: volcanoes on 128, basins on 103, canyons on 113 of 720 bodies.
- **Biomes:** "Canyons"/"Rifts", "Volcanoes", "Basins", listed from 0.15 % of the sample (the others need 0.5 %), and
  always when a feature's own probe point lands in it. Scatter: most rocks under canyon walls.
- The height bounds include the features' extremes (probe points at summits, caldera rims, basin centres and rims,
  trough centres), so no summit or canyon floor is clamped flat.
- Golden: 212 surface digests and 164 mapper digests moved, generation unchanged; .NET and Mono OK; `--validate` 0
  problems. Dev route: `/status` terrain info lists `style`, `features` and `featureProbes` (lat/lon/biome).
- Previews: `TerrainPreview <out> --per-kind 12 --per-style 4` also writes feature sheets with close-ups.

### B4. Clouds without any visual mod (optional)
A single generated cloud layer on the scaled body (our own shader, like the glow overlay), for planets with air when
EVE is not installed. **Owner: build it** (2026-12-03). EVE's layers replace it when EVE is present.

**B4 built (2026-12-03), first pass, seen in game.**
- Core `CloudLook.For(KspBodySpec)` derives the layer from the stored air and sky colour (nothing new saved; cosmetic,
  `CloudLook.Version` 1, not in the golden file). Solid bodies with at least 0.3 kPa get one of five kinds (taste):
  - **wet** (ocean or oxygen worlds at 240–340 K): white, 42–64 % cover, belts by latitude, swirled;
  - **deck** (300 kPa and up, or hot and 50 kPa): 90–98 % cover, sulfur-yellow when hot, grey-white when cool;
  - **haze** (under 170 K, 20 kPa and up): orange-brown, 85–95 %;
  - **wisps** (under 10 kPa): 6–16 %, mostly over the poles;
  - **scattered**: everything else, 20–45 %, tinted by the sky.

  Around sector 420.0.0 (720 bodies): deck 127, haze 65, wet 60, scattered 32, wisps 31. Decks hide many surfaces;
  a taste item.
- `CloudLook.Build` makes the cover map (R8, mips, the scaled UV layout) on the texture worker with the other scaled
  textures. The plugin's `CloudLayerScaled` draws it as a smooth shell (`ProceduralGalaxies/CloudScaled` shader:
  alpha-blended, lit by the system's star with a soft terminator, a little denser at the limb), drifting east one
  lap every 8 body days, faded with the scaled body.
- The shell is drawn at most 0.5 % of the radius above the ground: at the real cloud height (up to 3 % of a KSP
  radius) it showed as a second hard edge around the planet.
- `CloudLayerScaled.Wanted` is always true for now; the EVE emitter will switch it off for the bodies it covers.
- Dev route `GET /clouds`. In-game check: `tools/ingame/looksb4.py`. Previews: TerrainPreview's cloud sheets.
- Not yet: clouds seen from below (from the ground the scaled body is faded out, so the layer goes with it).
- **Full-cover kinds redrawn (owner taste review, 2026-12-05: "all looks good except the full-cover nonvolumetric
  clouds"; `CloudLook.Version` 2).** Deck and Haze were one near-uniform shell; what looked like gaps were mostly scaled-mesh
  mountains poking through it. Now, in our 2D layer:
  - an opaque deck shaded by `CloudLook.BuildShade` (belts bent by large swirls plus finer streaks, darkened by up to
    `ShadeDepth`: 0.32 Deck, 0.22 Haze), shell lifted 0.15 % above the highest scaled vertex, 12 days a lap;
  - above it `CloudLook.Upper`, a lighter, softer streak layer (coverage 0.4–0.6, opacity 0.35–0.45, 7× / 5× stretched
    east–west), 5 days a lap, so the two drift apart.
  - The cover map (`Build`) is unchanged, so EVE's volumetric deck is as before.
  - EVE's 2D clouds get the same two layers: the deck as an RGBA colour map (grey = 1 − depth × (1 − shade), opaque) at
    1.5× EVE's lap time, the streak layer as an alpha map at 0.6×. Seen on Looks-EVE: 7 layers for PG 420.0.0-2 (one
    scattered, three decks with streaks), decks shaded and clean.

### B6. Landforms (candidates 2026-12-05; three on in terrain version 3, all six in version 4)
Six landforms built in Core and previewed. As first built (this paragraph and the bullets down to "Switching picks on")
they were **not part of normal generation**: no stored or golden surface had any and `SurfaceGenerator.Version` stayed
2. Version 3 and version 4 (the last two bullets) switched them on.
- **Opt-in:** `SurfaceGenerator.Generate(..., landforms: LandformKinds.X)` asks for kinds; `PickLandforms` applies the
  body rules and one new draw per landform (six draws appended after the B3 ones, drawn always, used only when asked);
  `forceLandforms: true` skips the draw (previews). The spec stores `SurfaceLandforms` (counts and base sizes, like
  `SurfaceFeatures`); `TerrainField` (`TerrainLandforms.cs`) places each from the surface seed, streams 21–26 (noise
  seeds 27, 28). With none, every landform code path is skipped by one null test, so output is bit-identical.
- **Biomes** (new categories after Basins, so old biome indices keep their places): "Dune Fields", "Mesas", "Rift
  Floor", "Crater Rays", "Vent Fields", "Lava Lake". Scatter: no rocks on dunes or lava, talus under mesas, blocks on rays.
- **Shapes and places** (taste; numbers over 720 candidate bodies around sector 420.0.0 with all six allowed):
  - *Dune seas* (65 bodies: icy worlds with air, nitrogen, rocky, iron-red, desert): ergs 0.18–0.35 rad across in the
    lowest of eight sites off the ice caps, sand filling the basin up to a continent-noise contour; linear ridges
    (1.2–2.6 km apart, wandering, extra ridges in patches) or crescent barchans with slip faces and downwind horns that
    join into barchanoid chains; crests about 20–140 m, aligned to a prevailing wind by latitude (trades, westerlies, polar
    easterlies). Pale warm sand on deserts and nitrogen worlds, dark basaltic or organic sand elsewhere; small craters
    buried.
  - *Mesas* (24: iron-red, rocky with air, desert): fields 0.1–0.2 rad across in moderately high uplands; plateaus
    about 100–800 m tall with 2–3 terraces, cliff bands kept under about 50° (steepest 20 m step 1.9), talus aprons, the
    detail relief between them worn to an erosion plain; a noise cut that rises outward leaves big plateaus inside and
    buttes at the edge. Dark caprock, banded walls, pale plain.
  - *Rift valleys* (189: every kind with tectonics, fewest on old moons): great-circle graben 240 to about 1 000 km long,
    floor 3.6–10 km wide and 0.2–3 km down (deeper toward one fault), scarps no steeper than about 50°, shoulders up 22 % of
    the depth, 2–5 segments offset sideways with overlapping tapered ends, a gentle bend; the floor's detail relief and
    mountain ridges filled flat. Dark floor, bright fault faces.
  - *Rayed craters* (115: moons, airless rocky, dark rubble, carbon, greyer icy bodies; not on clean bright ice):
    1–3 fresh craters 3–25 km in radius, the old surface inside wiped, flat floor with a central peak and slumped
    terraces when complex, a raised rim and an ejecta blanket to about 3 radii, then 16–28 bright feathery rays to
    16–30 radii, and chains of craterlets along them. Rays are bright fresh rock, or blue-white fresh ice.
  - *Vent fields* (94: tiger-stripe worlds near the south pole, nitrogen and other icy bodies): 3–5 parallel fractures
    about 100–450 km long, 15–70 km apart, a blue trough with raised flanks, 3–6 vent pits each; long dark fans downwind where
    there is air (Triton), bright fallout otherwise (Enceladus).
  - *Lava lakes* (67: lava, sulfur, iron-red and other volcano worlds): 1–2 calderas of existing B3 volcanoes filled to
    30–60 % of their depth with a flat lava surface: dark crust plates and glowing cracks (`SurfaceSample.Glow`, so the
    glow overlays carry it; `SurfaceSpec.Glows` is true for a body with a lake). `TerrainField.LavaLakes` gives each lake's
    centre, radius, surface height and depth, and `LavaDepthAt` the depth at a point, for a later physics step.
- **Cost:** `TerrainField.Sample` +0.1–0.6 µs inside a landform's cap (about +10–40 %), under +0.1 µs averaged over
  the sphere; each landform is culled by a bounding cap or band first.
- **Determinism:** `GoldenCheck --landform-digest` digests every golden-system body with all six forced (968 of 970
  get some); .NET and Mono print the same digest. Bodies without landforms: golden unchanged under both, and
  `--bench-terrain` shows no change in cost.
- **Previews:** `TerrainPreview <out> --landforms --per-kind 12` writes `landform-<name>.png` (globe from two sides,
  map with the biome outlined, low-orbit and local close-ups, an oblique view) and `index.txt`. Since version 4 the rows
  show each body as the current version makes it (all its landforms), `index.txt` counts the bodies per landform for
  the current version, version 3 and every suitable body, and `--landform-only mesas,rifts` draws only those sheets.
- **Weak spots:** lava lakes are only a few kilometres across (a dot from orbit by day; the night glow shows them);
  rifts read as thin dark lines from orbit, their segment offsets only close up; rays do not show on clean bright ice
  (excluded there); barchans keep a trace of their grid; mesa strata are evenly spaced.
- **Switching picks on** (one change of terrain rules):
  1. `SurfaceGenerator.Version` 3, and in `Generate` add the picked kinds when `version >= 3` (for example
     `landforms |= version >= 3 ? Picked : LandformKinds.None`); version 2 keeps none, so the PARKED `surfaceVersion` pin
     (`Persistence/SurfacePins`) keeps landform-free ground under vessels parked at version 2, and stored surfaces keep
     their own.
  2. `SurfaceSpec.IsValid`: landforms only from version 3 (`Version < 3 && Landforms.Any`).
  3. Regenerate the golden file (`GoldenCheck -write`; `SurfaceDigest` already hashes landforms when present), check
     .NET and Mono, `--validate` 0 problems.
  4. The save already carries them: `BodySpecCodec` writes a `LANDFORMS` node in `SURFACE` when there are any.
  5. In game: landed round trips on a dune crest, a mesa top, a rift floor and a crater rim; lava lake physics separately.

- **Switched on (owner, 2026-12-05): `SurfaceGenerator.Version` 3** places rayed craters, dune seas and caldera lava lakes
  by default (`SurfaceGenerator.EnabledLandforms`); mesas, rift valleys and frost vents stay preview-only for later
  (rifts need their frequency cut to about 1 body in 12 first). Version 2 surfaces never get landforms, so ground parked
  under version 2 never changes; `SurfaceSpec.IsValid` accepts landforms from version 3 only. Golden regenerated (288
  lines), OK under .NET and Mono; `GoldenCheck --validate`: 100 000 systems, 544 715 bodies, OK. In game
  (`tools/ingame/b6landforms.py`, pgrings, landing and an F5/F9 landed reload each): crescent dunes on PG 420.0.0-101 b,
  the rayed crater on PG 420.0.0-2 e I, the lava lake on PG 420.0.0-2 c: all LANDED, ground ray steady (≤ 7 mm), altitude
  within 6 cm after the reload. PG 420.0.0-136 g V's crater did not appear: pgrings parks vessels in that system, so
  its ground is pinned to version 1, as designed.

- **Switched on (owner, 2026-12-06): `SurfaceGenerator.Version` 4** adds mesas, rift valleys and vent fields, so all
  six landforms are placed by default (`EnabledLandforms` = all).
  - **Version gate:** `SurfaceGenerator.LandformsAt(version)`: none before 3, `Version3Landforms` (dune seas, rayed
    craters, lava lakes) at 3, all six from 4. `Generate` masks every request with it, so version 3 never gets the new
    kinds even when asked for them and forced. `SurfaceSpec.IsValid` rejects a kind its version never made. Stored
    surfaces and PARKED `surfaceVersion` pins keep their own version, so ground under vessels parked at 3 stays as it
    was. Rendered at surface version 3, the new code reproduces the old golden file exactly (.NET and Mono).
  - **Rift valleys cut to about one body in twelve:** `SurfaceGenerator.RiftChance` keeps the candidate rules' share
    by style and kind but times `RiftShare` 0.33, so the bodies that keep a rift are a subset of the candidates' (half
    of them get two). Icy bodies whose B3 canyons are already called "Rifts" get none. Mean chance over the test sample
    1 in 12.8.
  - **Rift looks (first pass):** floors 9–24 km wide (was 3.6–10), segments stepping 0.4–0.8 floor widths sideways
    with longer tapers. Widened again in the realism pass below.
  - **Mesa looks (first pass):** terrace steps of uneven height (each 0.45–1.35 of the mean, from a per-field draw;
    risers as steep as before); wall beds of uneven thickness (0.2–1.8 of a mean bed, a sixth of the plateau height)
    and rock: pale cliff-formers, darker slope-formers, a few dark marker beds, one sequence per body that runs level
    through every mesa and butte. At KSP's vertex spacing (about 70 m) a wall shows a few beds.
  - **Realism pass (owner, 2026-12-06: "do our landforms look too dull and miniature-alike from far away?").** Still
    version 4 (no save holds it yet), all of it in mesas, rifts and vent fields, which version 3 never has, plus the
    tiger-stripe colour, which is gated on `Version >= 4`; dune seas, rayed craters and lava lakes are unchanged.
    Version 3 stays bit-identical: rendered at surface version 3 the golden file equals the one before version 4
    (.NET and Mono). Two new noises on the surface seed, streams 50 (detail) and 51 (warp), only for these kinds.
    - *Mesas:* the outline noise is domain-warped (bays and spurs a few km across) with a fourth octave; side canyons
      along a coarser noise's zero lines cut back into the plateau edges (not the interiors); each bench above the
      first widens by up to half its step where a 2–4 km noise says so, so benches pinch and swell instead of
      following the outline at a fixed offset (widening only moves risers apart, so no riser gets steeper); plateau
      height varies ±25 % over a few plateaus, the talus share 7–17 %, the apron with a 900 m texture; the erosion
      plain and benches carry 1.5 km hummocks (4 % of the height) and dry washes along 6 km noise lines. Cliff band
      1.1 × the smooth design's for the rougher outlines, the cut shifted so plateaus keep their extent.
    - *Rifts:* floors 9–40 km wide (at most 0.16 rad), width ±35 % and depth ±30 % along strike (90 km noise), scarps
      wandering ±450 m at 1.5–6 km (spurs and re-entrants), rounded segment ends (the floor narrows as a segment
      tapers out), shoulders up 40 % of the depth (was 22 %) over 1.25–2.25 floor half-widths, scarp band widened for
      the extra height and wander; the floor is filled but not flat: 2.5 km hummocks (5 % of the depth) and braided
      washes.
    - *Vent fields:* the fractures wander together (8 % of their spacing, 20 km cells) and each on its own (7 %),
      vary in width ±40 % and in depth from a quarter to 1.35 × along their length (they run in stretches), and are
      V-shaped with rounded rims; vents and probes sit on the wandering lines; pits 450–1700 m across (most small),
      fans 6–46 km (dark) or 3–23 km (bright), headings ±0.6 rad around the wind, spreads 0.08–0.4, each its own
      strength, with streaks.
    - *Colour for the orbit view* (albedo tied to the geology; steep parts known from each landform's own marks, so no
      extra height samples): mesas get a pale plain (paler in washes), mid-toned talus and benches, banded walls only
      on the risers and a dark caprock (about half the plain's brightness) with tone variation; rifts a dark floor
      (paler sediment in the washes), slightly paler shoulders and bright fault faces; vent troughs a muted
      blue-grey over darkened ground, varying along them; fans of varying tone. The tiger-stripe lineae (B2 style) use
      a muted blue-grey (0.53, 0.60, 0.65; was 0.40, 0.55, 0.66) that varies in tone and never covers the ice fully.
    - *Slopes* (`Slopes` scratch scan: 40 000 random points per landform on the 120 first systems of 420.0.0,
      steepest of four 20 m steps): mesas max 2.13 (was 2.31), share steeper than 50° 0.07 % (was 0.21 %); rifts
      0.09 % (was 0.35 %); vents unchanged (0.15 %). The extremes there (up to 6) are old craters, as before. Test
      walks: mesas 2.10, rifts 1.27, combined landforms 2.15 (limit 2.5).
    - *Cost* inside a landform's cap (`TerrainPreview --landforms` rows): mesas +0.8–1.1 µs per `Sample` (was
      +0.25–0.4), rifts +0.1–1.1, vents +0.45–0.8; over the sphere at most +0.15 µs; `--bench-terrain` over the golden
      bodies shows no measurable change.
    - *Previews:* `TerrainPreview <out> --landforms --realism --per-kind 12` writes `realism-<name>.png`: the orbit
      globe at true relief with the sun 35° up and haze by the body's air (limb glow), a low-orbit view, a far view
      from 15–50 km up toward the horizon and a near view from a few km up, both at true relief with aerial
      perspective. The usual landform sheets exaggerate slopes 1.5–8×, which made everything look like a clay model.
  - **Bodies with each landform** (720 candidates around sector 420.0.0, `TerrainPreview --landforms`):

    | Landform | version 3 default | version 4 default | every body that suits it |
    |---|---|---|---|
    | Dune seas | 65 | 65 | 166 |
    | Mesas | 0 | 24 (iron-red 11, rocky 7, desert 6) | 52 |
    | Rift valleys | 0 | 60 (lava 12, ice 11, rocky 8, icy moon 7, iron-red 6, moon 5, others 11) | 638 |
    | Rayed craters | 115 | 115 | 235 |
    | Vent fields | 0 | 94 (tiger stripes 46, nitrogen 18, ice 15, icy moon 15) | 240 |
    | Lava lakes | 67 | 67 | 128 |
    | No landform | 477 | 359 | |

    The candidate rules before the cut gave rifts to 189. Version 4: 305 bodies with one kind, 49 with two, 7 with
    three or four.
  - **Checks (after the realism pass):** golden regenerated (against the pre-version-4 file: 212 surface lines plus
    the header, and 68 mapper digests moved; generation, regions, small bodies and deep sky unchanged), OK under .NET
    and Mono; `GoldenCheck --validate`: 100 000 systems, 544 715 bodies, OK. `--landform-digest` (all six forced; its contract is the same digest on every runtime) is CD6FC078647DA89F under
    .NET and Mono (1200C38395CEC6C8 before version 4, 22492CD0D1577176 after the first pass). Core tests 717 pass, among
    them the version gate, version 4 bodies without the new kinds equal to version 3 (tiger-stripe worlds: heights and
    biomes equal, colours muted), the rift frequency, and walks through combined landforms.
  - **Weak spots left:** at true scale from a few km up, plains and rift floors still look smooth between the
    hummocks (the base terrain's own relief is the same as everywhere); the plateau tops are flat and evenly dark at
    close range (the ground textures carry the rest in game); mesa beds show only a few colour bands at KSP's vertex
    spacing; rifts on the largest worlds are still narrow next to the planet (a 40 km floor on a 700 km planet); vent
    troughs are smooth V-shapes without fine fracturing; the tiger-stripe lineae network still dominates those
    worlds' far view; heavy air (over 150 kPa) hides most of it from afar, as it should. Lava lakes, rays on clean
    ice and barchan grids as before.
  - **In game:** `tools/ingame/b6landforms4.py` on save `pgland` (a copy of pgtravel; never pgtest or pgrings), not run
    yet. Targets: a mesa top and a rift floor on PG 420.0.0-6 b (desert, 1.06 g, 13.7 kPa; mesa probe lat −24.79 lon
    161.19, rift floor lat −13.41 lon 123.79, floor 33.6 km wide), a vent-field fracture on Jeivon (S420.0.0/8, ice,
    0.33 g, 6 kPa, dark fans; lat −42.45 lon 9.23), optionally the airless tiger-stripe moon PG 420.0.0-18 d I
    (0.02 g, lat −74.02 lon 115.02). The script snaps to the landform's own probe from `/status` within 3°. pgtravel
    parks vessels in S420.0.0/2 (version 2), /136 and S417.0.0/0 (version 1), so those are avoided.

### Rock fields (looks B5 step 7, 2026-12-05; in game since 2026-12-05)
The owner drove a rover and found the ground flat and empty next to Parallax's Mun. Pebbles (step 6) cover 2–25 cm
and the stock-boulder scatter (P5 step 8) is 20 copies of one mesh per quad; nothing covered 10 cm – 3 m.
- **What:** Core `Rocks` makes nine meshes (angular boulders, slabs, rounded cobbles, three variants each): geodesic
  spheres pushed by noise, broken by flat cuts, sunk 20–40 % into the ground, normals split at sharp edges;
  140–170 triangles for cobbles, 240–300 for the rest. Sizes follow N(> D) = `PowerK` / D² (0.004 per m²): a dense
  field on the rockiest flat ground has about one cobble (0.1–0.4 m) per 2.7 m², one rock (0.4–1.2 m) per 45 m² and one
  boulder (1.2–3 m) per 430 m². `PGRockMod` (order 53) draws them instanced with `ProceduralGalaxies/Rocks`.
- **Ranges:** each rock to about 200 × its size (cobbles 30–80 m, rocks 80–240 m, boulders 240–600 m), dithered out
  over its last 30 %. Build cells of 12, 32 and 64 m per class; each class's cells drawn by halves (small, large).
- **Where:** `RockField`, a smooth field with features of a few hundred metres (mean dense crossing about 400 m): about
  30 % of the ground is dense field, 17 % sparse edge, 53 % clear (3 % of the density: a lone rock here and there).
  Times the ground family as the shader blends it (regolith, basalt, scree 1; cliff 0.85; rust dust 0.6; soil 0.45;
  soot 0.25; sulfur crust 0.2; water ice 0.04; nitrogen frost 0.02; sand and snow 0), slopes of about 20–40° and crater
  rims up to 1.7×, faces over about 50° down to 0.2×, and the biome from one terrain sample per quad corner (rays 1.6,
  mesas 1.3, craters and canyons 1.25, mountains 1.2, basins 0.75, shores 0.4; none on dunes, lava lakes, water,
  glowing lava or under the sea). Rough ground is rocky outside the fields too.
- **Counts and cost (estimates):** a camera inside a field that covers every range on rocky flat ground draws about
  6 500 (`RockTests`: 1 500 + 1 500 cobbles, 1 000 + 1 000 rocks, 750 + 750 boulders); a typical field edge 3 000–5 000.
  Cap 8 000. Building: at most 0.8 ms a frame. Drawing: world matrices kept per cell, batches remade only for a class
  whose drawn cells changed, so a still camera costs about 27 draw calls; driving remakes some batches most frames
  (an array copy of a few thousand matrices). Rocks and boulders cast shadows with the body-shadows setting, cobbles do
  not. Colliders: below.
  *Frame cost (2026-12-06):* landed, `PGRockMod.LateUpdate` took 0.41–0.49 ms and `PGPebbleMod.LateUpdate` 1.35–1.6 ms
  (Harmony method timer, `dpoolprof.py`): the pebbles walked every near quad's cells and multiplied every clump's
  matrix every frame. Now a quad's cells (pebbles) and its cells' half-class bits (rocks) are worked out again only
  once the camera has moved as far as the nearest of those decisions from its limit (the same result as every frame);
  pebble world matrices and pages are kept like the rocks'; rocks wholly 4 m past their own fade end (about half of a
  drawn half-class; the shader discards all of them, shadows too) are left out of the pages, refilled every 4 m of
  camera travel; rocks and boulders share pages (18 draws); per-instance arrays are trimmed to the page. Nothing drawn
  changes. `GET /scatter` `rockFields.pastFade` counts the rocks left out.
- **Look:** the terrain palette under each rock, brightness 0.62–1.12 per rock; detail from the slot's steep-ground
  textures (cliff, scree or basalt) triplanar in object space at 1.2 m × √size, the flat ground's texture as dust on
  upward faces and in the last 5 cm, so rocks sit in the ground. Without the rock shader (an older bundle) they draw in
  plain colour with the pebble shader.
- **Stock boulders:** `PGScatterMod` stays off on slots with rock fields (`PGRockMod.Covers`); the code stays.
  `POST /rocks {stockBoulders: true}` brings them back for comparison, `{density}` scales the fields (0–10).
  `GET /scatter` lists per slot `rocks`: drawn per class, capped, batches, cells, build and frame time, families.
- **In game, to check:** the shader compiles in all three bundles; rocks sit on the ground on slopes and at quad edges
  (the triangle split is read from the quad's index buffer); `frameMs` while driving; that a landed quad's transform is
  steady (else matrices are remade every frame); shadows fade with the rocks.
- **Colliders (2026-12-05, owner: "Can we make bigger than tiny rocks collideable with a setting?"; checked in game
  2026-12-05/06):** Settings tab, Ground card, "Rock collisions": Off, Boulders (1.2 m and up, the default since
  2026-12-06), Rocks and boulders (0.4 m and up, standing at least 0.25 m out of the ground).
  - *Tuning (2026-12-06):* the owner felt smaller rocks as "invisible things" with "bumps or launches". The "Show
    collision shapes" switch (same card) showed the colliders on the drawn rocks: low, half-buried, dusty rocks. A rock
    now collides only where its hull stands `RockColliders.MinExposedM` (0.25 m) clear (about half of the 0.4–1.2 m
    class keeps one, 98 % of boulders); rock tops carry less dust (`_DustCover` 0.3). Drive test (`tools/ingame/
    rockdrive.py`, save `pgrocks`, Prospector Rover at 0.7 throttle, four 30 s routes): terrain only 2 196 m, no jolts;
    boulders 1 630 m, 3 jolts, no breakups (one route blocked by a boulder); every rock 0.4 m+ 352 m, 40 jolts, one
    rover broken apart; rocks 0.25 m clear 461 m, 23 jolts, two broken apart. Hence boulders as the default. Per install in `PluginData/Settings.cfg` (`PG_GROUND { rockCollisions }`), not per save: rocks are
  not part of the galaxy, and like stock Planet Scatter it is a choice about the machine; it takes effect at once, in
  flight too. Cobbles and pebbles never collide; with Planet Scatter off nothing is drawn, so nothing collides.
  - *Where:* rocks at or above the size within 150 m of any loaded, unpacked vessel on the body (an EVA kerbal or a
    second rover counts; not the camera), released beyond 180 m. Packed vessels keep the colliders already around them
    but get no new ones, so time warp on rails does not remake them. The same cells as the drawing (shared when drawn),
    so collider and drawn rock are the same rock. Map view does not stop them.
  - *Shape:* one convex `MeshCollider` per rock from a 48-vertex hull of its mesh (Core `RockColliders.Hull`,
    farthest-point insertion, 92 triangles, cut flat 5 % below the ground). The drawn surface lies at most 2.9 % of the
    rock's size outside it (1.7 % on average; under 9 cm on a 3 m boulder); hollows are bridged. The rock's own matrix
    under the quad's transform, the quad's layer (15) and its collider's physics material, like stock's ground.
  - *Reload safety:* before a collider is made, its bounds (plus 0.1 m) are tested against the part bounds of every
    loaded vessel on the body, packed or not: colliders, and mesh renderers too, because KSP's wheels and legs are
    raycast wheels whose tyres have no collider. On overlap the rock is skipped and stays skipped while that vessel
    stays loaded on the body (the visit), so turning the setting on among rocks, a density change, or a save from before
    rock fields never throws a vessel. Limits: the test is box against box, so a rock merely beside a part's box is
    skipped too; a rock a vessel leans on when its quad is rebuilt (rare under a vessel) comes back passable.
  - *Cost (estimates):* a dense field on flat rocky ground has about 1 740 colliders within 150 m of a rover (1 570
    rocks, 165 boulders; 165 with Boulders only), up to 2 500 live with the 150–180 m band; crater rays on rough ground
    reach 4 700, capped at 4 000 a slot (made nearest first). Colliders are pooled per mesh under one inactive root,
    hulls built once on a worker thread and pre-cooked (`Physics.BakeMesh`). Making them: 0.5 ms a frame, a first fill
    of 1 700 in roughly one to two seconds; driving at 30 m/s needs about 220 a second (four a frame). A walk of the
    cells near the vessels runs every 4 m of travel. Memory: a few MB for 2 500. A floating-origin shift moves them all
    with the quads, as it moves the quads' own colliders.
  - *Dev:* `GET /scatter` → `rockFields.colliders` (level, live, max, pooled, skipped now and this session, built this
    session, buildMs, frameMs, vessels, settled, hulls); `POST /rocks {colliders: off | boulders | rocks}` sets the
    level for the session (not saved).
  - *In game, to check (`M1-VERIFY` in `PGRockMod.Colliders.cs`):* wheels, legs and kerbals stand and drive on rocks
    and parts crash on them at speed; the collider sits where the rock is drawn (non-uniform scale, lean, sink) and
    follows floating-origin shifts; a vessel saved among rocks, or with the setting switched on under it, is not thrown
    (`skipped` counts them); colliders are made in time ahead of a fast rover; `frameMs` and the first-fill time; that
    the pre-cooked hull is not cooked again per collider.
- **Open taste questions:** density (`PowerK`) and field share; rocks a little darker than the ground on average
  (fresh lunar rocks are brighter than regolith); cobble shadows; which texture the rocks wear (steep family now); more
  boulders on rims and rays only, or more of every class there; whether the clear ground should be emptier.

## C. Visual mods (research 21–23)

### What the research found
- **EVE Redux** (research 21): blackrack's (`LGhassen`), 1.11.7.2, MIT. One texture loader carries LGPL-3 code from
  Kopernicus.
  - Nodes `EVE_CLOUDS`, `EVE_CITY_LIGHTS`, `EVE_SHADOWS`, `PQS_MANAGER` and `EVE_TEXTURE_CONFIG`, each holding
    `OBJECT { body = <bodyName> }`. For us that is `PGSlotNN`.
  - Configs are read from GameDatabase when the main menu loads. The public `Apply()` (the Alt+0 editor's button)
    rebuilds every body; there is no per-body apply.
  - **One bad node** (a missing texture or body) stops every later body's clouds, Kerbin's included.
  - Textures are looked up by name in GameDatabase, so a texture generated in memory works once registered.
    KSPCommunityFixes caches lookups forever: keep one entry per name and swap the texture inside it.
  - The radius is copied at apply, so EVE must apply again after every re-skin.
  - Giants have no PQS, so their clouds need `PQS_MANAGER` entries in place before the first main menu.
- **Volumetric clouds** (research 23): a build of EVE Redux itself (branch `release-5`, 3.2.2), installed instead of
  it. Source MIT; builds, blackrack's configs and textures Patreon-only.
  - The volumetric node is `layerRaymarchedVolumeV5` (older `layerRaymarchedVolume` configs no longer load).
  - It needs coverage and cloud-type maps (8-bit, no mips).
  - The same Apply path works. It is GPU-heavy; frame-splitting is the main control.
- **Scatterer** (research 22): 0.0878 public (dev 0.0908; Patreon builds run ahead), GPL-3.
  - Every key is the slot name.
  - Atmosphere tables are generated on the GPU and cached on disk per radius hash: about 20.5 MiB each, never
    cleaned up.
  - The planets list is re-read every scene; `Atmo` and `Ocean` nodes when a body loads by distance. There is no
    reload-all: unload a body and it reloads in range.
  - Generated bodies need `mainSunCelestialBody = PGSlot00`, `cloudIntegrationUsesScattererSunColors = True` and
    `sunsUseIntensityCurves = False`.
  - **Re-skin hazard:** unload the slot from Scatterer, wait a frame, then re-skin.
  - **Even with no slot configs:**
    - Scatterer instances the material of `<body>Ring` objects. The ring now feeds whatever material its renderer
      draws with (fixed, 8f20876).
    - Kerbol's flare may draw from generated systems. That is the first probe.

### Design
- **Core describes; the plugin emits.**
  - Core gives each planet a neutral `CloudDescription` and `SkyDescription`: layers, coverage field, cloud kinds,
    colours, scale heights, ocean colour. They are versioned and deterministic.
  - Plugin emitters turn them into EVE flat layers (every build), volumetric layers (when the `release-5` build is
    detected) and Scatterer `Atmo`/`Ocean` nodes.
  - Each mod is reached by reflection only; without it, nothing changes.
- **On a system load, in this order:**
  1. unload the slots from Scatterer, wait a frame;
  2. re-skin;
  3. write our config nodes into a shipped stub file's nodes (cleared at startup, because the EVE editor's Save would
     write ours into it);
  4. register the generated textures by stable names;
  5. call EVE's Apply;
  6. let Scatterer reload the bodies in range.
- **Guarding EVE's "one bad node" failure:** every texture is registered before its node is written, and every node is
  checked against the live bodies first.
- **Scatterer's disk cache:** one ~20 MiB table per generated radius with air. Owner decision: let it grow (stock
  Scatterer behaviour), or have the mod delete the tables it caused, by hash, when a system unloads.
- **First version:**
  - EVE: flat cloud layers on planets with air only; no particle volumes, city lights, eclipse shadows or giants.
  - Scatterer: atmospheres for planets with air; oceans later.

### C1. EVE Redux, first version (2026-12-04)
- `Compat/EveClouds` (reflection only): each slot with air offers its `CloudLook` and cover map; once offers settle,
  the stub `GameData/ProceduralGalaxies/Compat/EVE.cfg` gets one `EVE_CLOUDS` `OBJECT` per live slot (2D layer,
  `AlphaMap` R8 cover under a stable GameDatabase name per slot, colour 0–255, altitude capped at 1.2 % of the radius,
  a cloud shadow) and EVE's clouds manager runs `Setup()`. The stub is emptied at every main menu. Any failure turns
  EVE support off for the session. While EVE is active our own layer is not drawn.
- **Probes on Looks-EVE (1.11.7.2, no config pack), `tools/ingame/lookseve.py`:**
  - V1: 1–4 layers per system, `Setup()` 10–78 ms, no errors; our own layers off;
  - V2: swaps 643 → 0 → 643, no exceptions;
  - flight: from orbit the layer sits over the terrain, lit correctly; from the ground EVE's clouds show in the sky.
  - In the Tracking Station, deck worlds show a bright vertical band. Checked at four sun angles (2026-12-04): it
    moves with the terminator, so the light direction is right; it is EVE's 2D cloud lighting (light × 2, then a hard
    cut past the terminator) or KSP's atmosphere glow over the layer. Cosmetic; left for the taste pass.
  - Not yet probed: V3 (formats: R8 works), V4 (editor Save), V5 (KSPCommunityFixes cache), V6 (volumetric build).

- **Volumetric build (V6, Looks-Volumetric, the owner's 3.1.1):** the same 2D layers load there (1–4 per system,
  `Setup()` 8–77 ms, no errors through swaps). Raymarched layers for generated planets come later (C3).

### Sky colours over coloured ground (owner, 2026-12-04: "some Duna-like planets have blue tints")
- Cause: the sky colour followed the gas only, so nitrogen skies were blue over rust and sand. Near home 45 of 65
  iron-red and 30 of 33 desert worlds had blue skies (PG 420.0.0-0 c: rust ground, 122 kPa nitrogen).
- Fix (`AtmosphereLook`, sky rules 2, `KspMapper.Version` 5): on rocky worlds and moons without oxygen the sky leans
  toward the ground's colour (dust), by how coloured the ground is; full weight under 200 kPa, at least 0.65 above
  340 kPa (owner: red worlds should not look blue). Grey and dark ground and other kinds keep the gas colour. Clouds
  and Scatterer follow the sky colour. Now all 65 iron-red and 33 desert worlds near home have warm or white skies.
- Skies already stored in a save (rules 1) are upgraded once when the save loads (`SKY` node `rules`), so the system
  you are in changes too; the ground is not touched.
- In game (Almost-Stock, KSP's own atmosphere): PG 420.0.0-0 c (pinned to version 1 terrain, mildly tan ground) went
  from a blue to a neutral grey-white sky; rust worlds get butterscotch. Golden: 97 mapper digests; Mono OK;
  `--validate` 0 problems.

### C3. Volumetric clouds, first pass (2026-12-04, the owner's 3.1.1 build)
- On the volumetric build, wet, scattered and deck skies also get a `layerRaymarchedVolumeV5` (field meanings read
  from EVE's MIT `release-5` source): our cover map, a broad cloud-type map (`CloudLook.BuildTypes`), Worley noise,
  default raymarching, light-volume and phase settings, and cloud types placed as shares of the KSP atmosphere depth:
  - wet and scattered: "Low cumulus" 2–6 % and "Towering cumulus" 2–12 % of the depth, blended by the type map;
  - deck: one stratiform "Deck" 6–16 % of the depth.

  The 2D shell stays for far views; the volume takes over from 9 % of the radius down to 5 %. Maps are readable on
  this build (it samples coverage on the CPU).
- In game (Looks-Volumetric, PG 420.0.0-0 c): EVE builds the layer without errors (Scatterer logs "Raymarched
  volumetric cloud mapped" for the slot); from the ground a cumulus bank on the horizon, from 6 km a cloud field with
  shadows on the ground. Haze and wisps keep the 2D layer only.
- Taste and tuning left: densities, heights, type mix, coverage per kind, painter tiles, droplets and lightning (none).

### C2. Scatterer, first version (2026-12-04)
- Core `ScatterSky.For(KspBodySpec)`: Rayleigh coefficients follow the stored sky colour (0.03/km, more with thicker
  air), the scale height puts Scatterer's top at 0.76 of KSP's atmosphere depth (stock Kerbin's ratio), grey Mie haze
  (three times more under hazy, overcast or dusty skies). Cosmetic, `ScatterSky.Version` 1, tested.
- `Compat/ScattererAtmo` (reflection only): at the main menu every non-star slot gets a planets-list entry, switched
  off (sun `PGSlot00`, `cloudIntegrationUsesScattererSunColors = True`, `sunsUseIntensityCurves = False`, no flat
  scaled model, no ocean). At each re-skin the slot's `Atmo` node is written into the stub
  `GameData/ProceduralGalaxies/Compat/Scatterer.cfg` at once, with `flattenScaledSpaceMesh = 0` and
  `adjustScaledTexture = False` (both would put the previous planet's mesh or texture back), and the entry gets
  load/unload distances of max(1e8 m, 150 R) and twice that, and the star's colour.
- **Off in the Tracking Station**, where swaps re-skin slots mid-scene; on in every other scene.
- **Probes on Looks-Scatterer (0.0878 + its stock configs), `tools/ingame/looksscat.py`:**
  - p1, no slot configs: no Scatterer errors or exceptions; our ring keeps its shader and lighting; no Kerbol flare
    seen from a generated system;
  - p2: in flight Scatterer binds the slots, finds our `Atmo` node, builds the table on the first visit
    ("Atmo generation successful") and draws the limb glow from orbit and the sky from the ground; no exceptions;
    the expected "No light found for PGSlot00" fallback to the retargeted main light.
- Not yet: oceans, eclipse casters, the companion star as a second sun, pre-warming tables, the cache policy
  (open owner question), TS swaps with effects loaded (avoided by the gate).

### Probes, on the fresh installs
- **EVE:** V1–V6 (research 21 §9).
- **Scatterer:** research 22 §9, first the Kerbol flare and our ring's lighting.
- **Volumetric:** the nine checks of research 23 §6.3, on the owner's copy.

### Open questions for the owner
- **Volumetric clouds:**
  - which release the owner's copy is (R5 3.x, or older), and whether to also target the reportedly free R3;
  - whether generated clouds are on by default when it is present (GPU cost);
  - whether Deferred is installed.
- **EVE:**
  - clouds on giants (needs `PQS_MANAGER` and the slot list at startup);
  - which config pack the test install uses (BoulderCo, or a popular third-party pack);
  - detail textures shipped as files, or generated.
- **Scatterer's cache** (above).

### Mono heap size (found 2026-12-04 during P4's probes; main cause fixed 2026-12-05)
- **Symptom.** In a long test session Mono's used heap after a full GC reached about 4 GB (P5: 1.3–1.4 GB). A heap
  that size makes every collection slow, which fits the owner's report of low FPS with spikes.
- **Measured on a fresh KSP** (`pgtravel`, rounds of a scene change and 20 swaps between two systems): each round left
  about 190 MB behind for good (about 9.5 MB per swap); Unity's native memory stayed flat.
- **Cause: a stock bug that parking triggers.** `CommNetVessel.OnDestroy` calls `onPlanetariumTargetChanged.Add` where it
  means `Remove`, so every destroyed vessel stays subscribed, and the whole vessel (parts, ProtoVessel, snapshots) can
  never be collected. Parking destroys and recreates every vessel of a system on each swap. Found with the dev-build
  leak census (`Diagnostics/LeakWatch.cs`: `GET /leaks` counts tagged objects still alive after a GC; `POST
  /leak-holders` walks static fields to whatever still holds them). It reported `GameEvents.onPlanetariumTargetChanged
  .events[].evt.m_target.vessel` for all 33 stale vessels.
- **Fix:** `StockFixes/CommNetVesselLeak.cs`, a postfix on `CommNetVessel.OnDestroy` that removes the handler. After
  it, the heap after each scene change stayed at 1100, 1131 and 1135 MB over three rounds (before: 1218, 1413, 1583).
- **Still open:**
  - Within one scene, 20 swaps still add 150–250 MB that the next scene change gives back (bounded).
  - **P4 reload trips leaked (found and fixed 2026-12-05, see below):** each trip with a flight reload kept every vessel it restored in flight
    and some it parked (per round of `p4step2.py trips`: +11 restored ProtoVessels, +2 parked vessels, Mono +160–345 MB
    after a GC in the Tracking Station; four rounds: 1683, 1841, 2004, 2348 MB). In-flight re-skins without a reload
    leak nothing (8 re-skins: 0 stale). The holder scan (`POST /leak-holders`, now queued and run on the next frame;
    statics, every live MonoBehaviour and ScriptableObject, revisiting objects reached by a shorter path) finds no
    managed path to them, also when it walks Unity's own types (UnityEvent listeners included; 20 million steps). So the
    holder is native-side (a coroutine iterator or a callback Unity holds) or Mono's conservative collector keeping an
    old flight state alive through a stray stack value. On a fresh game one round leaves only a few (2 parked, 1
    restored); the 11-per-round climb showed over repeated rounds.
    Next tool: Unity's memory snapshot (`UnityEngine.Profiling.Memory.Experimental.MemoryProfiler.TakeSnapshot`, if the
    player allows it), which records native references too. Loading a save clears it.
  - **Likely cause (from the decompile, 2026-12-05; to verify in game):** a stock leak plus a gap in our scan.
    - Every `PartSet` subscribes to two GameEvents and only its finalizer unsubscribes, so none is ever collected
      (`PartSet.HookEvents`). `Vessel.Load` builds new ones, so each flight scene leaves its loaded vessels behind,
      the traveller included.
    - A leaked Vessel keeps its CommNet node, whose `Net` is the scene's network as it was when the scene ended. Through
      each node's callbacks (`CommNode.OnNetworkPreUpdate` → `CommNetVessel` → `vessel`) that network holds every vessel of
      the scene and its ProtoVessel; its `nodeLinkEnum` keeps the last node removed (a parked vessel's).
    - This fits the counts: per round, 11 restored = 10 of L (arrival network of G → L) + 1 of G (arrival network of
      home → G), and 2 parked = one per departure network. In-flight re-skins leave nothing because the live network
      keeps running. The scan missed it because `CommNode` is a Dictionary, and the scan walked a collection's items but
      not its own fields. Loading a save should not clear this chain; that observation needs re-checking.
    - Fixes: `StockFixes/SceneSwitchLeaks.cs` (PartSet sweep at scene unload; `FlightDriver.FlightStateCache` cleared
      outside flight; a destroyed `FlightIntegrator.ActiveVesselFI` cleared, since it holds the last flight's active
      vessel), `StockFixes/CommNetVesselLeak.cs` (a destroyed vessel's node callbacks cut), and
      `TravelTransaction` dropping its traveller, Game and scenario once flight reloads. Each has a dev switch
      (`POST /leak-fixes`). The scan now walks those fields, closed-generic statics, and deeper explicit roots.
  - **Fixed and measured (2026-12-05).** With those fixes the restored and parked protos were freed, but old vessels,
    travellers and PartSets still piled up (+70 MB a round). The deeper scan reached all of them through stock components
    that subscribe and never unsubscribe: part modules on `OnEVAConstructionMode`, delta-v stage data on
    `onDeltaVAppAtmosphereChanged`, `onVesselChange`, `onVesselReferenceTransformSwitch`, and scaled-space vessel objects
    on `TimingManager`'s late update. `StockFixes/DeadHandlerSweep.cs` (run at scene unload by `SceneSwitchLeaks`) removes
    every GameEvents and TimingManager handler whose owner is a destroyed Unity object (20–150 per flight unload).
    Fresh KSP, four rounds of `p4step2.py trips` (all pass), Mono after a GC in the Tracking Station: 1264, 1321, 1237,
    1263 MB (before any fix 1683 → 2348; with the first fixes only 1318 → 1536). Old vessels steady at 3, travellers at
    2, PartSets +4 a round. KSP Community Fixes' MemoryLeaks patch sweeps the same way; with both, ours finds less.

## D. Test installs
- Fresh copies of the Almost-Stock install, one per visual mod: "Looks-EVE", "Looks-Scatterer", "Looks-Volumetric"
  (with the owner's files), each with the mod's own dependencies only.
- **Owner check:** disk space. Each copy is about 6 GB (Almost-Stock is 5.8 GB; the disk has 959 GB free).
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
