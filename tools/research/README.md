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
