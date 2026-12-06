# Research tools

Small tools written for the research notes in `docs/research/`. They are not part of the solution, the mod or CI.

## PoolStats (research 17)

Body-count distributions of generated systems after KSP mapping, and the coverage of candidate pool layouts. Re-run it
whenever the generator or the mapper changes, before changing `PoolLayout`.

```bash
dotnet run -c Release --project tools/research/PoolStats -- 100000
```

The argument is the number of stars per sample (default 20000). `run-100k.txt` is the output behind research 17
(generatorVersion 1). The 100 000-star run takes a few minutes.

## TerrainPreview (P3 terrain)

Pictures of generated surfaces (`SurfaceGenerator` + `TerrainField`), to judge terrain and colours without starting KSP.
It scans stars outward from a sector, picks a few bodies of each solid kind (an equal share of airless, atmosphere and
oxygen bodies where they occur, spread over the radii) and writes PNGs to the output folder. Re-run it after any
change to the surface rules.

```bash
dotnet run -c Release --project tools/research/TerrainPreview -- <outDir>
```

Prefix `DOTNET_ROLL_FORWARD=Major` where only a newer .NET runtime is installed. The default run (48 bodies) takes
about 10 seconds.

- `<kind>-NN-map.png`: equirectangular map, 1024 × 512, longitude −180…180 from left to right (east to the right),
  north up. Sample colour times a hillshade lit from the north-west; water (`HasOcean` and height < 0) is a flat blue tint.
- `<kind>-NN-globe.png`: orthographic globe centred on 20° N, 0°, lit from the upper left, east to the right as KSP
  shows it.
- `<kind>-NN-biomes.png`: one flat colour per biome category; the legend is in `index.txt`.
- `sheet-<kind>.png`: the globes of one kind in a grid. The number in each cell is the body number.
- `index.txt`: per body the kind, KSP radius, gravity, atmosphere, spec and measured height range, the share of the
  map sitting at the height clamp, ocean and biome coverage, the terrain parameters and the file names.

Options: `--per-kind 8`, `--exaggeration 8`, `--map-width 1024`, `--globe-size 384`, `--seed 0x92678FBC1719A9CB`
(the default, the "Kerbal" seed), `--sector 420,0,0`, `--max-stars 20000`, `--kinds Ocean,Lava`. The exaggeration
applies at a 600 km radius and scales with the radius, so every body size shows the same metres of relief per pixel;
it never goes below true slopes. Without that, a 30 km moon with 3 km of relief turns black at the setting a 700 km
planet needs.

`--ground` (looks phase B5, research 24 step 1) draws the close-up ground families instead of planets:

- `ground-<family>.png`, 2048 × 2048: the albedo tiled 2 × 2 at half resolution (look for seams), the same lit by its
  normal map, one tile at full resolution under a low sun, and the height (alpha). All from the decoded DXT level 0.
- `ground-style-<style>-<kind>.png`, 2048 × 1024: one scanned body per style and kind, its low, mid, high and steep
  families multiplied by its palette colours and lit; top row half a tile (about 1 m), bottom row 4 × 4 tiles (8 m).
- `index.txt`: per family the render and DXT times, sizes, mean colour and height percentiles; per style sheet the
  body's `GroundLook`.

`--ground-size 1024` sets the texture size. `--max-stars 0` skips the planet scan (a minute) and writes the family
sheets only.

`--landforms` (looks phase B6) draws the six landforms (`SurfaceLandforms`; terrain version 3 places three, version 4
all six) instead: for each, up to three scanned bodies the current version's rules give it to, each shown as that
version makes it with all its landforms (forced past the draw, with only that landform, if fewer than two), one row each in
`landform-<name>.png` (dunes, mesas, rifts, rays, vents, lavalakes): a globe centred on the landform, the other side,
the colour map with the landform's biome outlined in magenta and yellow rings at each landform, a top-down close-up at
about low-orbit scale, a local top-down close-up, and an oblique view from a few km up with vertical exaggeration. Each
panel is also written alone. `index.txt` gives how many of all candidates get each landform (the current version's
default, version 3's, and every body that suits it with the draw forced), and per row the body, the placed landforms,
the biome's share of the map, the panel scales and the cost per `TerrainField.Sample` with and without its landforms.
`--per-kind 12` (720 candidates) takes about 90 seconds. `--landform-only mesas,rifts` draws only the named sheets
(dunes, mesas, rifts, rays, vents, lavalakes); with `--globe-size 640` the panels are larger.

`--landforms --realism` draws far views at true relief instead, to judge how the landforms read from orbit and from
high up (the sheets above exaggerate slopes 1.5–8×): `realism-<name>.png`, one row per body, the orbit globe (sun about
35° up over the landform, haze by the body's air thickening toward the limb, a limb glow), a low-orbit view, a far view
from 15–50 km up looking toward the horizon and a near view from a few km up, both with aerial perspective (optical
depth from the sea-level pressure, scale height a tenth of the atmosphere depth, haze in the sky colour). Each panel is
also written alone (`-orbit`, `-low`, `-far`, `-near`). It uses only Core's public surface API, so for a before/after
comparison the same tool can be built against an older Core.

## unity-assets (research 16)

A minimal reader for Unity serialized files (format 21, no type tree), used to read stock prefab values out of
`KSP_x64_Data/sharedassets9.assets` (the PSystem scene) and `resources.assets`. Read-only; it never writes game files.

```bash
python3 -I tools/research/unity-assets/dump2.py tools/research/unity-assets "<KSP>/KSP_x64_Data" <pathIDs>
```

- `usf.py`, `lib2.py`: file and object reader.
- `dump2.py`: components of a GameObject.
- `mbs.py`: MonoBehaviour fields (AFG, fader and others).
- `pqs.py`: PQS and ocean children.
- `mat.py`, `shaders.py`: materials and shader names.
- `texdata.py`, `ramp.py`, `nrm.py`: texture formats, colour ramps, normal-map channel layout.

Path IDs of the stock scaled-space objects are listed in research 16.
