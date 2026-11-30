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
