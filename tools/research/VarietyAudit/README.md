# VarietyAudit (surface features, wave 0 unit W1)

Measures how much generated solid bodies repeat: the 2026-12-09 variety audit (research 30 §1 and §8.5) turned into a
tool, plus the descriptors and clusters of research 30 §8.7. It samples systems from the whole galaxy, generates and
maps each one as the plugin does (`ScaleProfile.Stock`, `PoolLimits.Default`), and writes the variety scorecard that
`tests/variety/scorecard-v<N>.txt` holds. Not part of the solution, the mod or CI.

```bash
DOTNET_ROLL_FORWARD=Major dotnet run -c Release --project tools/research/VarietyAudit -- <outDir> --sample audit
```

## What it samples

`VarietySampler` (Core, `Surface/Variety/`) draws stars about uniformly per star over the galaxy: a table of every
sector column's expected stars (`SectorGenerator.ExpectedStarCountQ16` summed over z, Q16), a point drawn in proportion
to it, the sector of the column that point falls in, and the star at the same fraction of that sector's real star count
(a sector whose jittered count is zero draws again). Four galaxy seeds, the same as the 2026-12-09 audit. Draw `k` of a
seed never depends on how many draws are made, so the samples nest:

| sample    | systems per seed | systems  | solid bodies | time on 32 threads |
|-----------|------------------|----------|--------------|--------------------|
| `reduced` | 250              | 1,000    | 3,444        | 3 s; 25 s with descriptors |
| `audit`   | 5,000            | 20,000   | 67,454       | 30 s; descriptors add about 73 ms per body per thread |
| `1m`      | 74,250           | 297,000  | 1,008,559    | 7 min; 12 min with descriptors on the audit prefix; 8 GB peak (9.4 GB with `--v5`) |

`reduced` is the first 250 draws of every seed, `audit` the first 5,000 (the 2026-12-09 audit itself: the same bodies,
`bodies.csv` equal line for line after sorting), `1m` the first 74,250. A run writes one scorecard block per sample it
contains.

One known difference from the 2026-12-09 audit's `collisions.py`: within-system repeats. The Python script read the
crater presence from `bodies.csv`, where it is rounded, so one body just below the 0.15 threshold
(`G3C6EF372FE94F82B/S271.262.1/781/4`, seed 1, Ice/Classic, presence 0.1499999) printed as `0.15` and fell in
"moderate"; the Core key reads the exact double and gives "sparse", like its sibling `/781/3`. So `collisions.py`
counted 1,069 systems with a repeat (0.0879 of multi-body systems) and 1,298 same-look sibling pairs, where this tool
counts 1,070 (0.0880) and 1,299. The exact-key numbers here are the baseline; the headline 7.0 % of systems (8.8 % of
multi-body systems) is the same.

Memory: the tool keeps every body in memory and runs with server GC. Peak resident memory on 32 threads: `reduced`
0.2 GB; `audit` 0.8 GB without descriptors (0.5 GB with `DOTNET_gcServer=0`, about 1.5 times slower;
`DOTNET_GCConserveMemory=7` saves about 10 %) and 1.4 GB with them; `1m` 7.8 GB with descriptors on the audit prefix
(8.2 GB measured without them). `--v5` (W8) adds the planet state's projection per body: `1m --v5` peaks at about
9.4 GB (9.30 and 9.42 GB in two runs on 32 threads, 501-514 s), about 1.5 GB above `1m` without it. Its per-body fields
live in a side object made only under `--v5`, with the small vocabulary strings interned; that did not lower the peak
measurably. On a machine with less than 16 GB, try `1m` with `DOTNET_gcServer=0` (measured on `audit` only), and run
`--v5` on `audit`.

## Options

- `--sample reduced|audit|1m` or `--systems-per-seed N` (default: audit).
- `--surface-version V`: map at an older surface version (`KspMapper` surfaceVersion). Default: the current one.
- `--descriptors-below K`: measure `SurfaceDescriptor` (10,000 directions) for systems with draw number below K
  (default 5,000, the audit prefix); `--no-descriptors` skips them; `--directions N` changes the point count.
- `--csv` / `--no-csv`: write `bodies.csv` and `descriptors.csv` (default: when at most 200,000 bodies).
- `--sheets`: contact sheets (`sheet-random48.png`, `sheet-top-look.png`, `sheet-clusters-top7.png`).
- `--threads N`: worker threads (default: all cores).
- `--scorecard <file>`: write the scorecard. `--check <file>`: compare every line with a committed scorecard; the exit
  code is 1 when a line differs.
- `--v5` (surface features W8): adds the `keys5.*` and `base.*` families below to every block and writes
  `v5-projection.txt` (or `--v5-report <file>`). Off by default. `--check` compares these families only where the
  committed block has them, so `--v5 --check` against a scorecard written without them still checks every other line.

## Outputs

- `analysis.txt`: the audit's report (sections 1-11 as the 2026-12-09 audit wrote them) and three new sections: the
  collision view (12: plug-in, Miller-Madow and Chao-Shen entropy, Chao1, collision-effective looks, same-look pairs per
  1,000 bodies, within-system repeats, per-class rows), descriptors and clusters (13), and the NMI table (14).
- `bodies.csv`: one row per solid body, the audit's columns.
- `descriptors.csv`: the descriptor vector (version 1) of every described body and its cluster.
- the scorecard: see below.

## Scorecard

Written from one 1 M run (all three blocks; descriptors on the audit prefix), and checked against with `--check`:

```bash
DOTNET_ROLL_FORWARD=Major dotnet run -c Release --project tools/research/VarietyAudit -- <outDir> --sample 1m \
    --surface-version 4 --scorecard tests/variety/scorecard-v4.txt
```

Never edit a scorecard by hand: when a change moves the pinned lines on purpose (a new cloud kind, a mapping change),
re-run the tool. `[block]` headers, then `name value` lines; `#` lines are comments. Five families:

- `sample.*`: what a sample depends on besides the surface generator: `KspMapper.Version`, `CloudLook.Version` and the
  pool limits (`PoolLimits.Default`), which drop or reclassify bodies and decide the cloud part of L2. The reduced
  regression test checks these first: when they differ, the scorecard is out of date and is regenerated; that is not a
  variety regression.
- `keys.*`: from the frozen L1/L2/L3-v4 keys (`LookKeyV4`) only, computed by Core `VarietyScorecard.KeyLines`, so the
  reduced regression test (`VarietyRegressionTests`) recomputes them exactly. The headline numbers are
  `keys.l3.effective` (2^H), `keys.l3.collisionEffective` (1 / Σp², unbiased), `keys.l3.pairsPer1000` (expected
  same-look pairs among 1,000 random bodies) and `keys.system.repeatShare` (systems where two solid bodies share an L3
  look). `keys.class.weightedEntropyBits` is plug-in; `keys.class.weightedMillerMadowBits` is the estimator research 30
  §8.6 states its target in (and `weightedChaoShenBits` for comparison). `keys.class.<class>` rows (classes with at
  least 2 % of bodies): bodies, share, collision-effective looks, entropy-effective looks (plug-in), plug-in entropy
  (bits), entropy-effective looks (Miller-Madow, Chao-Shen), same-look pairs. In a small class the plug-in 2^H is biased
  low and can read below the collision count (Rényi-2 is never above Shannon for a true distribution): compare the
  corrected columns. `keys.class.smallestLarge` is the smallest collision-effective count among large classes with at
  least `VarietyScorecard.MinClassPairs` (100) same-look pairs, so a class with too few pairs to measure (or none,
  "inf") cannot stand for it; class floors are meant for `[audit]` and `[1m]`, where every large class clears that.
- `look.*`: the audit's 384-direction measurement (L5, orbit-colour cells, archetypes, near twins).
- `desc.*`: descriptors and clusters, only in blocks where every body has a descriptor. `desc.clusterTop7Share` and
  `desc.clusterTop20Share` are research 30's metric (k = 64 over the whole vector). At version 4 they are 18.3 % and
  45.7 % in `[audit]` (targets: under 25 % and 45 %), although the grey cratered ball is 31.8 % of bodies: relief and
  hypsometry split that look into many clusters. So the block also has the same k-means over the blocks
  seen from orbit only (`SurfaceDescriptor.OrbitVisibleBlocks`: albedo spectrum, colour, cover, features):
  `desc.orbitClusterTop7Share`, `Top20Share` and `Top1Share` (31.8 %, 58.6 % and 6.1 % in `[audit]`), and
  `desc.orbitK8Top1Share`, the largest of 8 orbit-only clusters, where most of the grey ball falls together (24.8 % of
  `[audit]`, 31.8 % of `[reduced]`). Which of these the later floors use is for the owner's wave 0 review; the k = 64
  all-block metric stays as research 30 defines it.
- `nmi.*`: normalised mutual information, MI / min(H), between what decides a body (kind, class, style, atmosphere,
  archetype) and each downstream choice.
- `keys5.*` (`--v5` only): the same lines as `keys.*` with the frozen L3-v5 key (Core `LookKeyV5`) and its class (kind
  × stored regime, "Kind/-" before a surface stores a regime). At versions 1-4 the L3-v5 key is the L3-v4 key,
  character for character (`keys5.l3DiffersFromV4` counts exceptions: 0), so version 4 re-baselined under L3-v5 is the
  `keys.*` numbers. The class lines differ: before version 5 the L3-v5 class is the kind.
- `base.*` (`--v5` only): the rows research 30 §8.6 marks "to measure in wave 0" that need the planet state. The state is
  computed at surface version 5 (`SystemState.Compute(system, 5)`) on the sampled systems, whatever version the
  surfaces are sampled at, so these project what the state layer will drive onto today's surfaces: regime shares
  (`base.regime.*`), kind × regime classes with the version-4 looks inside each (`base.kindRegime.*`, the same columns
  as `keys.class.*`), the (kind, regime, 50 K band) cells with at least 0.5 % of bodies (`base.cell.*`, floor 30
  collision-effective looks), dead-lid bodies (`base.dl.*`: share, collision-effective looks, and the albedo-pattern
  baseline of research 30 §8.6 over the bodies with descriptors: the spread of the bare lightness sd, which counts every
  scale, and the share and power of the albedo spectrum in degrees 1-4, which count only the large patterns), the cloud
  and haze looks of Table A (Core `ProjectedAir`: `base.air.*`, the top look's share against the ≤ 3 % target, the
  hidden share, the covered bodies' looks, the tholin hazes under the visibility floor and the two readings close to a
  threshold), archetype, main-unit age and liquid shares, the projected L3-v5 key (`base.projL3.*`: the version-4 key plus
  the state's regime, age, liquid and air components, as if each were visible: a ceiling on what wiring them in buys,
  not a variety measurement) and the Vendi score per kind (`base.vendi.*`: exp of the entropy of the eigenvalues of
  K / n, cosine kernel on the standardised descriptor vectors; only in blocks with descriptors).

## Descriptors (`SurfaceDescriptor`, vector version 1)

10,000 Fibonacci directions per body through `TerrainField`: hypsometry (16 bins of height between the 1st and 99th
percentile), relief and height spread, slopes over a 1 km baseline (every 4th point, 8 bins), the real orthonormal
spherical-harmonic power of height and albedo to degree 32 (`SphericalHarmonicPower`, polar axis +y, grouped by octave),
bare and from-orbit OKLab colour (mean and spread), four dominant colours, biome entropy, ocean / cap / glow / cloud
cover and the feature bits. The cap cover counts directions where the field draws the cap more than half in
(`GroundMaterial.Frost` above 0.5: its ragged edge, never over the ocean). `DescriptorClusters` standardises the vector
(each of the eight blocks weighted to the same total) and runs k-means (k = 64, k-means++ from a fixed seed, ties to the
lower index): the same clusters on every run and thread count.
