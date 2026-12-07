# P3 research: procedural terrain on pool slots (PQS, materials, oceans, biomes)

> Written for P3 (2026-11-30) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`. Line references such as `PQS.cs:4470` point into that decompile, which is not in the repo; regenerate it with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`. Plan built on it: `docs/p3-plan.md`.

Scope: KSP 1.12.5 `Assembly-CSharp` (ILSpy output, cited as `File.cs:line`), plus the repo's
`src/ProceduralGalaxies/Pool/BodyReskinner.cs` (cited `BodyReskinner.cs:line`) and `docs/m1-results.md`.
Line numbers are the decompile's own. Its control flow is padded with `while(true){switch(n){case 0: continue;} break;}`
noise, which I ignore. Nothing from Kopernicus/BurstPQS sources was read or copied; where research 01/05 relied on them,
I only check the claim against stock.

Legend: **[code]** read in the decompile; **[derived]** arithmetic or inference from code; **UNVERIFIED** needs an
in-game probe (each one has a suggested probe in §9).

---

## 0. Answers in brief

1. Stock collects mods with a recursive walk of the PQS GameObject's *child* transforms. The walk skips any child that
   has its own `PQS`, so an ocean's mods are never included. It sorts by `order` (unstable sort) and keeps only mods that
   have `modEnabled`, `activeSelf` and `!modExpansionDisabled`. This runs on every `StartSphere`, so `RebuildSphere`
   picks up added or disabled mods (`PQS.cs:4470-4611`, `4629-4711`, `1150`).
2. Every candidate stock mod is texture-free maths, apart from LandControl's optional height map and its scatter assets.
   But the stock `Simplex` seeds from **`UnityEngine.Random`** into a **static** table (`Simplex.cs:155-178`). LibNoise is
   pure integer hashing (`GradientNoiseBasis.cs:226-237`). Several mods call native `AnimationCurve`/`Gradient`.
3. **Recommendation: write our own `PQSMod` subclass** that computes height and colour from Core's deterministic field.
   It is allowed: the base class is public and its callbacks are virtual (`PQSMod.cs:3-147`). It is safe if the mod is
   pure, never throws, gives true height bounds, and uses no static mutable state. Disable the template's terrain mods
   with `modEnabled = false`; never destroy them.
4. Each PQS clones its material in `ApplyTerrainShaderSettings` (`PQS.cs:970-984`). The four quality slots are references
   shared with the template. The look comes mostly from vertex colour plus the template's detail textures. Shader
   property names are not in code (UNVERIFIED).
5. An ocean is two things. The **`CelestialBody.ocean` flag** (with its fog and density fields) drives buoyancy, splash
   detection and contracts. A **child PQS** draws the water. The flag can change at runtime. Adding or removing the child
   sphere at runtime is fragile (`ChildSpheres` is cached forever, `PQS.cs:610-633`). Make ocean presence a slot
   archetype.
6. A procedural biome map is viable: `CBAttributeMapSO.GetAtt` is virtual (`CBAttributeMapSO.cs:217`). It still needs a
   real `Attributes[]`, and `displayname` set by hand.
7. QuadMeshColliders use the rendered quad mesh (`PQSMod_QuadMeshColliders.cs:41-56`), so collision always matches our
   heights. LandControl scatter is visual only, seeded by quad name, and keyed to the template's land classes. Disable it
   for P3.
8. Measured in M1, Duna's stack costs about 7.6 µs per vertex for height alone. A quad is 225 vertices (default). Budget
   ours at no more than 2 µs per vertex for height and colour together. That is about 0.45 ms per quad and 1.8 ms per
   subdivision of four quads.

---

## 1. `PQSMod` base class and how PQS drives it

### 1.1 Fields [code]
- `PQSMod : MonoBehaviour` (`PQSMod.cs:3`).
- `public PQS sphere` (`:6`), `public PQS.ModiferRequirements requirements` (`:9`), `public bool modEnabled = true`
  (`:11`), `public int order = 100` (`:13`).
- `internal bool overrideQuadBuildCheck` (`:15`) and `[SerializeField] internal bool modExpansionDisabled` (`:18`).
- `OnSetup()` base: `requirements = Default`; if `modExpansionDisabled` then `modEnabled = false` (`:43-64`). **An
  override must call `base.OnSetup()` first and then OR in its own flags.**

### 1.2 Callbacks and where PQS calls them [code]

| Callback | Called from | Per |
|---|---|---|
| `OnSetup` | `Mod_OnSetup` in `SetupMods` (`PQS.cs:4605`) | each `StartSphere` / `SetupExternalRender` / `SetupLaunchsitePlacementRender` |
| `OnPostSetup`, `OnSphereStarted` | `StartSphere`, only when alive and with a target (`PQS.cs:1198-1199`) | sphere start |
| `OnSphereStart` → bool | `StartSphere` when not forced (`:1172`), `ResetAndWaitCoroutine` (`:1416`, `:1456`) | start attempt. If any mod returns true, the default "go alive" is skipped (`:3711-3815`) |
| `OnSphereReset` | `ResetSphere` (`:1318`) | reset / rebuild |
| `OnSphereActive` / `OnSphereInactive` | `ActivateSphere` (`:2233`) / `DisableSphere`, `DeactivateSphere` (`:2243`, `:2265`) | |
| `OnSphereTransformUpdate` | `PQS.FixedUpdate` (`:2881-2885`) | physics frame |
| `OnPreUpdate` / `OnUpdateFinished` | `UpdateSphere` coroutine (`:1972`, `:2008`) | frame |
| `OnQuadCreate` / `OnQuadDestroy` | `QuadCreated` (`:1793`, via `PQ.cs:1034`) / `DestroyQuad` (`:1798`) | quad |
| `OnQuadPreBuild` | `BuildQuad` (`:4950`) | quad build |
| **`OnVertexBuildHeight`** | `BuildQuad` (`:4962`), **`GetSurfaceHeight`** (`:7361-7369`), `CreateMaps` (`:1594`) | **vertex** |
| **`OnVertexBuild`** | `BuildQuad` (`:4963`), `CreateMaps` (`:1595`); **not** `GetSurfaceHeight` | **vertex** |
| `OnMeshBuild`, `OnQuadBuilt` | `BuildQuad` (`:5029-5030`) | quad build |
| `OnQuadUpdateNormals` | edge-normal update (`:6838`) | quad |
| `OnQuadUpdate` | never called (`Mod_OnQuadUpdate` defined at `:4428` with no caller) | dead |
| `GetVertexMaxHeight/MinHeight` | `SetupBuildDelegates` sums them into `radiusMax/Min/Delta`, `halfChord` (`:4795-4800`) | setup |

- The dispatch loops **do not check `modEnabled`** (`:4022-4057`, `:4059-4197`). Only `SetupMods` filters. So toggling
  `modEnabled` has no effect until the next `SetupMods`, which runs in `StartSphere` at `:1150`.
- `GetSurfaceHeight` also runs from `PQ.Subdivide` for each child-quad centre (`PQ.cs:1025`), from
  `CelestialBody.TerrainAltitude` (`CelestialBody.cs:1826`), and from `PQSCity.Orientate` (`PQSCity.cs:780`).
  **So heights must be a pure function of `directionFromCenter`.**

### 1.3 `SetupMods` / `GetChildMods` [code]
- `GetChildMods(gameObject)` walks the children of the **PQS GameObject**:
  - It skips the PQS transform itself (`:4637`) and **skips any child that has a `PQS` component, without recursing**
    (`:4654`). This is why the ocean sphere's mods stay out of the planet's stack.
  - It takes `GetComponents<PQSMod>()` and recurses into grandchildren (`:4667-4682`).
  - **Mods placed on the PQS GameObject itself are never found.**
- It sorts with `List.Sort((a,b) => a.order.CompareTo(b.order))` (`:4490-4492`). `List.Sort` is not stable, so **mods with
  equal `order` have no defined relative order**.
- For every collected mod, including ones about to be dropped, it sets `sphere = this` and caches the LandControl,
  AerialPerspective and CBT references (`:4505-4548`). It then **keeps** a mod only if `modEnabled &&
  gameObject.activeSelf && !modExpansionDisabled` (`:4550-4587`).
- It runs `Mod_OnSetup()`, then ORs every mod's `requirements` (`:4605-4611`). Requirements set inside `OnSetup` count.
- `SetupBuildDelegates` turns the requirement flags into build steps (`:4713-4801`):
  - `MeshColorChannel` → `mesh.colors` from `vertColor` (`:4117-4128`, `:4301-4312`).
  - `MeshCustomNormals` → computed normals; otherwise normals = `directionFromCenter` (`:4104-4115`, `:4217-4232`).
  - `VertexMapCoords` → lat/lon/u/v (`:4024-4039`).
  - `UniqueMaterialInstances` → `useSharedMaterial = false` (`:4794`).
- `ResetModList()` is `internal` (`:4624`). Stock calls it from `PSystemSetup.cs:1169, 1338` and
  `ROCManager.cs:687, 736`. We don't need it: `RebuildSphere` → `StartSphere` re-runs `SetupMods`.

### 1.4 `VertexBuildData` [code] (`PQS.cs:78-135`)
- Fields:
  - `buildQuad`, `globalV`, `directionFromCenter` (Vector3d), `directionD`, `directionXZ`, `vertIndex`
  - `vertHeight` (double, starts at `radius`)
  - `vertColor` (Color)
  - `u,v,u2..v4`, `gnomonicU/V`, `allowScatter`, `gnomonicPlane`, `latitude`, `longitude`, `gnomonicUVs[6]`
- **One static instance is shared by every sphere**: `private static VertexBuildData vbData` (`:484`). `Reset()` only
  clears `buildQuad` (`:132-135`).
- In `BuildQuad`, per vertex (`:4956-4964`): `globalV = quadMatrix.MultiplyPoint3x4(cacheVerts[i])`,
  `directionFromCenter = globalV.normalized`, `vertHeight = radius`, `vertIndex = i`, then all heights, then all
  colours. `allowScatter = true` is set once per quad (`:4952`).
- **`vertColor` is never reset between vertices**, so the first colour mod must *assign* it. LandControl does this by
  writing black at `PQSLandControl.cs:1206`.
- **`latitude/longitude/u/v` are filled only when some mod requires `VertexMapCoords`.** `BuildVertexMapCoords` computes
  them with `Math.Asin` (`:5048-5109`). It also writes the instance fields `sphere.sx/sy`, which LandControl reads
  (`PQSLandControl.cs:1242`, `1269`). Otherwise they hold stale values.
- In `GetSurfaceHeight` there is no `buildQuad`. `vertIndex` is the leftover member (`:7365`), and `OnVertexBuild`
  does not run.

---

## 2. Candidate stock mods

Cost class per vertex, in relative terms: **T** trivial, **L** about one noise octave, **M** several octaves, **H** a
voronoi cell search or a loop over land classes.

| Mod | Fields | Computes | Pure maths? | Cross-platform determinism | Cost |
|---|---|---|---|---|---|
| `VertexSimplexHeight` (`PQSMod_VertexSimplexHeight.cs`) | `seed, deformity, octaves, persistence, frequency` (`:6-14`) | `vertHeight += simplex.noise(dir)·deformity` (`:34-37`). Bounds ±deformity (`:39-47`). Requires `MeshCustomNormals` (`:30`) | yes | Simplex perm from `UnityEngine.Random` (see 2.1) | L·octaves |
| `VertexSimplexHeightAbsolute` | same (`:6-14`) | `+= (noise+1)/2·deformity` (`:34-37`). Bounds ±deformity, though the real range is [0, deformity] | yes | same | L·octaves |
| `VertexHeightNoise` (`PQSMod_VertexHeightNoise.cs`) | `noiseType` {Perlin, Ridged, Billow}, `deformity, seed, frequency, lacunarity, persistance` (floats), `octaves`, `mode` (`:7-28`) | `+= noiseMap.GetValue(dir)·deformity` (`:61-64`). **Only a max bound**: min is the base 0 (`:66-69`). Odd: requires `MeshColorChannel` (`:46`) | yes | LibNoise: integer hash plus double maths (2.2). Exact | M (8 gradient lookups per octave) |
| `VertexRidgedAltitudeCurve` (`PQSMod_VertexRidgedAltitudeCurve.cs`) | `deformity, ridgedAdd*` (seed, freq, lacunarity, octaves), `ridgedMinimum, ridgedMode, simplexCurve` (AnimationCurve), `simplexHeightStart/End, simplex*` (`:8-34`) | ridged × simplex, gated by altitude above `sphere.radiusMin` through `simplexCurve.Evaluate(t)` (`:75-173`). Bounds [0, deformity] (`:175-183`) | yes, but uses Unity `AnimationCurve` | native `AnimationCurve.Evaluate`: UNVERIFIED across OSes. Depends on the other mods' bounds through `radiusMin` | M |
| `VoronoiCraters` (`PQSMod_VoronoiCraters.cs`) | `deformation, voronoiSeed/Displacement/Frequency, craterCurve, jitterCurve` (AnimationCurve), `simplexSeed/Octaves/Persistence/Frequency, jitter, jitterHeight, craterColourRamp` (Gradient), `rFactor, rOffset, colorOpacity` (`:7-53`) | height from a Voronoi distance plus simplex jitter through curves (`:61-69`). **Colour reuses the field `r` set by the height callback** (`:71-93`). **No height bounds** (base returns 0). Intermediates are `float` (`:37-45`) | yes, needs AnimationCurve and Gradient objects | LibNoise Voronoi exact; curves native (UNVERIFIED) | **H**: `Voronoi.GetValue` scans 5×5×5 cells × 3 hashes = 375 hashes (`LibNoise/Voronoi.cs:112-125`) |
| `HeightColorMap` / `HeightColorMap2` | `landClasses[] {name, altStart, altEnd, color, lerpToNext}`, `blend`; v2 adds `minHeight, maxHeight` (`HeightColorMap.cs:8-33`, `HeightColorMap2.cs:31-37`) | colour by normalised height. v1 normalises with `sphere.radiusMin/radiusDelta`, i.e. **every mod's declared bounds** (`HeightColorMap.cs:67-90`). v2 uses its own `minHeight/maxHeight` (`HeightColorMap2.cs:71-102`) | yes | float `Color.Lerp` | T to L (linear search) |
| `VertexSimplexNoiseColor` | `seed, blend, colorStart, colorEnd, octaves, persistence, frequency` (`:6-18`) | lerp(start, end, simplex) (`:40-44`) | yes | Simplex seeding (2.1) | L·octaves |
| `VertexColorNoise` | as VertexHeightNoise plus `blend` (`:14-28`) | grey = LibNoise (`:66-73`) | yes | exact | M |
| `PQSLandControl` (`PQSLandControl.cs`) | `landClasses[]` (altitude, latitude and longitude `LerpRange`s; coverage and noise Simplex; colours; `alterRealHeight`, `minimumRealHeight`, `alterApparentHeight`; scatter amounts) (`:107-171`). Global `altitude/latitude/longitude` blend Simplexes (`:836-873`), `useHeightMap/heightMap` (`:826-828`), `vHeightMax`, `createColors`, `createScatter`, `scatters[]` (meshes and materials) (`:822-834`) | Height: per-class weights from altitude, `sphere.sy/sx` and noise. It **can change heights** (`:1201-1391`) and writes `vertColor = black` (`:1206`). Colour: weighted class colours; **alpha = normalised "apparent" height** (`:1396-1541`). Scatter (§7) | maths, plus optional `MapSO` and scatter assets | Simplex seeding. Lat/lon come from `Math.Asin` (`PQS.cs:5050-5098`) | **H**: 3 Simplexes plus one coverage Simplex per class (height), plus one noise Simplex per active class (colour). Requires `VertexMapCoords` (`:1004`) |
| `AltitudeAlpha` | `atmosphereDepth, invert` (`:6-8`) | `vertColor.a = (h − R)/depth` (`:22-43`) | yes | exact | T |
| `FlattenOcean` | `oceanRadius` (`:6`) | clamps `vertHeight ≥ R + oceanRadius`, stored as **float** (`:15-41`). Bounds 0 | yes | exact, but float rounding of the radius (~cm at 1e6 m) | T |
| `QuadMeshColliders` | `maxLevelOffset, physicsMaterial` (`:6-10`) | not per vertex: adds a `MeshCollider` sharing `quad.mesh` on quads at level ≥ `sphere.maxLevel − |offset|` (`:17-56`) | n/a | n/a | per quad: PhysX cook on the main thread |

Other texture-free stock mods worth knowing: `VertexHeightNoiseVertHeightCurve2` (ridged add/sub × simplex × curve,
`:78-176`), `VertexVoronoi` (`:236-244`, **H**), `VertexSimplexMultiChromatic` (4 Simplexes → RGBA, `:73-90`),
`VertexColorSolid` (`:20-23`), `VertexHeightOffset` (`:13-16`), and `VertexPlanet` ("Fractal Planet": continents, ocean
level and land-class colours from about 6 Simplexes plus a ridged noise; it **mutates `simplex.persistence` per vertex**,
`PQSMod_VertexPlanet.cs:288-347`). Avoid the map-based ones: `VertexHeightMap` (it samples `heightMap.GetPixelFloat(u,v)`,
`PQSMod_VertexHeightMap.cs:46-49`), `VertexColorMap*`, `MapDecal*`, `VertexSimplexHeightMap`, `TextureAtlas`.

### 2.1 Stock `Simplex` [code]
- The seed setter (`Simplex.cs:155-178`) calls `UnityEngine.Random.InitState(seed)`, then `p[i] = Random.Range(0,255)`
  for i < 255, then `SetupPermTable()`. That copies the **static** `p` into a per-instance `perm[512]` (`:199-205`).
- Consequences:
  - It is **not `System.Random`**, which contradicts research 05's guess.
  - It **overwrites `UnityEngine.Random`'s global state** every time a seeded `Simplex` is built (every `OnSetup`).
  - An unseeded `new Simplex()` (`:181-184`) gets whatever table the last seed left.
  - The values are not a permutation (0..254 with repeats, and `p[255]` is left untouched).
  - The noise maths itself is pure double `+ − *` with `fastfloor` casts (`:221-241`, `:258-471`, `:489-513`).
  - Every temporary is an **instance field** (`:53-147`), so it is **not thread-safe even per instance**.
- Cross-OS determinism depends on Unity's native xorshift `Random`. It is very likely identical on one Unity build, but
  **UNVERIFIED**. Calling `UnityEngine.Random` off the main thread is probably refused (UNVERIFIED), so stock-mod setup
  cannot run on a worker.
- The static `SimplexNoise` (`SimplexNoise.cs:105-127`) seeds from the *current* `Random` state with no `InitState`. Only
  `VertexHeightNoiseVertHeightCurve3` uses it.

### 2.2 Stock LibNoise [code]
- Perlin, Billow and Ridged seed each octave as `(Seed + i)`, with no RNG (`Perlin.cs:94-123`, `Billow.cs:94-124`,
  `RidgedMultifractal.cs:105-166`).
- The gradient is `(1619x + 31337y + 6971z + 1013·seed) & 0xFFFFFFFF` → table lookup → dot product
  (`GradientNoiseBasis.cs:122-237`). The interpolation is polynomial (`Math.cs:109-125`).
- Ridged spectral weights use `Math.Pow(f, −1.0)` once at setup (`RidgedMultifractal.cs:170-177`). In practice that is
  1/f exactly, but libm is not guaranteed.
- Voronoi uses `ValueNoise` integer hashing (`ValueNoiseBasis.cs:15-30`) and `Math.Sqrt` (`Voronoi.cs:193`).
- **The modules are deterministic and stateless**: they are safe to evaluate off-thread, and need no Unity call.

### 2.3 Transcendentals in stock terrain (corrects research 05 §4.4)
- The height noise itself needs no transcendentals.
- They come in through:
  - `BuildVertexMapCoords` (`Math.Asin`, `PQS.cs:5050-5096`): feeds `VertexHeightMap`, LandControl lat/lon bands and
    anything else that uses u/v.
  - Native `AnimationCurve`/`Gradient` evaluation: VoronoiCraters and the *Curve* mods.
  - `RidgedMultifractal` setup (`Math.Pow`).

---

## 3. Our own PQSMod

### 3.1 Allowed? Yes [code]
- `PQSMod` is public and unsealed, and every callback is `public virtual` (`PQSMod.cs:43-147`).
- Stock finds mods by `GetComponents<PQSMod>()`, which returns subclasses (`PQS.cs:4667`).
- The PQS hierarchy is never written to save files, so a mod type in our assembly has no persistence impact.

### 3.2 What must be set
- **Placement.** Put it on a **new child GameObject of the root PQS GameObject**. Not on the PQS object itself (never
  collected, `:4637`), not under the ocean PQS (skipped, `:4654`), and not on an object with a `PQS` component. Keep
  `activeSelf` true (`:4561`).
- **`sphere`.** `SetupMods` assigns it (`:4507`). Set it yourself too, because `BodyReskinner.BuildScaledMesh` calls
  mods directly (`BodyReskinner.cs:701-702`).
- **`order`.** Pick a value **unique** in the stack (unstable sort, `:4492`).
  - If any template colour mod stays enabled, give ours a higher order so it overwrites colour.
  - Keep it below `UVPlanetRelativePosition`. That mod rewrites UV/UV2 in `OnQuadBuilt`, so its order only matters
    among `OnQuadBuilt` users (`PQSMod_UVPlanetRelativePosition.cs:10-34`).
  - Research 01 reports the Kopernicus orders: CBT 10, QuadMeshColliders 100, UVPlanetRelativePosition 999999. Stock
    orders are asset data and **UNVERIFIED**.
- **`modEnabled = true`.** Do not touch `modExpansionDisabled`.
- **Layer.**
  - Irrelevant for a mod with no renderer or collider. Quads take the **PQS GameObject's** layer
    (`PQS.cs:1780`; children `PQ.cs:1033`), and LandControl scatter hard-codes layer 15 (`PQSLandControl.cs:588`).
  - Copy `pqs.gameObject.layer` for consistency. Research 05's insistence on `LOCAL_SPACE` is harmless but not needed.
- **`OnSetup`.** Call `base.OnSetup()`, then `requirements |= MeshCustomNormals | MeshColorChannel`.
  - Without `MeshCustomNormals`, the normals are the sphere direction and the terrain lights as if flat (`:4104-4115`).
    Stock height mods all set it (e.g. `PQSMod_VertexSimplexHeight.cs:30`).
  - **Do not request `VertexMapCoords`.** That saves two `Asin` per vertex and keeps everything a function of `dir`.
- **`GetVertexMaxHeight` / `GetVertexMinHeight`.** Return **conservative true bounds**. They feed:
  - the horizon culling distance (`PQS.cs:2520`)
  - `radiusMin/Delta`, used by HeightColorMap and the curve mods
  - the warp minimum periapsis (`TimeWarp.cs:1550-1576`)
  - the part-collider proximity checks (`PQS_PartCollider.cs:898-938`, `PQS_ColliderAdvanced.cs:724-763`)
  - the camera altitude logic (`Vessel.cs:7931`)

  These are also called during `ResetSphere` → `ResetLaunchsitePlacementRender` → `SetupBuildDelegates` with the *old*
  mod list (`PQS.cs:1351`, `1557`), so they must return 0 when the mod has no parameters yet.

### 3.3 Pitfalls
- **Static state and reentrancy [code].**
  - Shared statics in `PQS`: `vbData` (`:484`); `verts/uvs/normals/triNormals/vertRel/planetRel` (`:526-536`);
    `cacheColors/cacheUV2s..4s/cacheTangents/tan1/tan2` (`:432-446`); even the loop counter `itr` (`:370`, used in
    `StartSphere` at `:1135`).
  - `UVPlanetRelativePosition` overwrites the static `PQS.cacheUVs/cacheUV2s` on every quad (`:12-33`).
  - So: **never evaluate PQS (`GetSurfaceHeight`, `BuildQuad`, stock mods) off the main thread, and never call
    `GetSurfaceHeight` from inside our vertex callbacks.** It resets and refills the static `vbData` (`:7363-7368`).
  - Our mod must hold **no static mutable state**. One instance per slot; the Core field object immutable; no per-vertex
    allocation.
  - Carrying data from `OnVertexBuildHeight` to `OnVertexBuild` in instance fields (as VoronoiCraters does) works
    because BuildQuad calls them back-to-back (`:4962-4963`). Guard it by checking that the cached direction matches.
- **Exceptions loop.**
  - If anything throws inside `UpdateQuads`, `isThinking` stays true. The next `PQS.Update` then calls `RebuildSphere()`
    and logs "PQS X: Restarted" (`PQS.cs:2888-2930`). **A throwing mod causes a rebuild every frame.**
  - Validate parameters in Core. Wrap `OnSetup` and fall back to a flat field. The per-vertex code must not be able to
    throw.
- **`isBuildingMaps`.**
  - Read only by `MapDecal`/`MapDecalTangent`, to switch from quad-bounds culling to an angle test when there is no
    `buildQuad` (`PQSMod_MapDecal.cs:157`, `232`).
  - Set by `SetupExternalRender` and `CreateMaps` (`PQS.cs:1475-1482`, `1577`), and by our `BuildScaledMesh`
    (`BodyReskinner.cs:692`).
  - Our mod should simply never read `buildQuad`.
- **Adding or removing mods at runtime.**
  - `RebuildSphere` = `ResetSphere` + `StartSphere(false)` (`:1357-1361`). `StartSphere` re-runs `SetupMods` and
    `OnSetup` (`:1150-1151`).
  - **Add**: create the child GameObject, then `RebuildSphere`.
  - **Remove**: prefer `modEnabled = false` then `RebuildSphere`. That is restorable for A→B→A. `Destroy` is deferred;
    the dead entry stays in `mods[]` until `Mod_OnUpdateFinished` sees a null and calls `ResetModList` (`:3929-3975`).
  - Keep one mod GameObject per slot for the session and swap only its parameters. That avoids GameObject churn.
  - On a slot that is not the main body, `RebuildSphere` leaves it reset, not alive. `PQSMod_CelestialBodyTransform`
    brings it alive only when `FlightGlobals.currentMainBody == body` (`PQSMod_CelestialBodyTransform.cs:497-535`).
    This matches M1 Bug 4.
- **`ResetLaunchsitePlacementRender` (confirmed).** Every `ResetSphere` calls it (`PQS.cs:1351`). It forces:
  - `PQSLandControl.createColors = createScatter = true`
  - `PQSAerialPerspectiveMaterial.modEnabled = true`
  - `maxFrameTime = savemaxFrameTime`, a value captured at `Start` (`:809`)

  It then re-runs `SetupBuildDelegates` (`:1523-1557`). Consequences:
  - Turning LandControl colours or scatter off with flags does not survive a rebuild. Disable the whole mod
    (`modEnabled = false`), or overwrite colour from a higher-order mod.
  - You cannot keep AerialPerspective off with `modEnabled`.
  - Changing `pqs.maxFrameTime` at runtime is reverted by the next reset unless you also set the private
    `savemaxFrameTime`.
- **Material instancing.** If any mod requests `UniqueMaterialInstances`, every quad clones the material
  (`PQS.cs:1719-1738`, `4794`). Ours must not request it.

### 3.4 Recommendation: our own mod, with the template's *infrastructure* mods kept
- **Keep** CBT (activation and fade), QuadMeshColliders, UVPlanetRelativePosition (shader UVs), MaterialSetDirection,
  AerialPerspectiveMaterial, AltitudeUV if present, and PQSROCControl (it is harmless: ROCs match `celestialBody.name`,
  so none spawn on a slot, `PQSROCControl.cs:219`).
- **Disable with `modEnabled = false`** every template height and colour mod:
  - VertexHeightMap, Simplex*, HeightNoise*, Voronoi*, LandControl, HeightColorMap*, VertexColor*
  - the template's anomalies: `PQSCity`/`PQSCity2` (subclasses of `PQSSurfaceObject : PQSMod`, `PQSCity.cs:8`,
    `PQSSurfaceObject.cs:1`), plus `MapDecal*`/`FlattenArea*`. Duna's anomalies would otherwise sit on our terrain.
- **Why ours, not a stock configuration:**
  1. **Determinism.** Stock Simplex seeding goes through `UnityEngine.Random` and a static table. Curves and gradients
     are native. LandControl/HeightMap use `Asin`. Core's field is golden-tested.
  2. **One function, every consumer.** The same immutable field drives:
     - PQS quads
     - `GetSurfaceHeight`, used by physics, landed-vessel placement and PQSCity
     - the scaled mesh and scaled colour texture, **on workers** (stock mods can't run there, §3.3)
     - the procedural biome map (§6)
     - Core unit tests
  3. **Correct bounds** (`GetVertexMax/Min`). VoronoiCraters declares none and VertexHeightNoise no minimum.
  4. **Cost control** (§8). LandControl and Voronoi are the expensive stock mods.
  5. **The same result whatever the template.** A Duna, Mun or Moho clone all get identical terrain logic.
  6. **No licence question.**
- **What stock offers that ours lacks.** Scatter and the texture-quality heightmaps; we drop both in P3. A stock-only
  fallback (Simplex + HeightNoise(Ridged) + HeightColorMap2 + VertexSimplexNoiseColor, seeded from Core) would work for a
  quick visual prototype, with the §2.1 caveats.
- **Change `BodyReskinner.BuildScaledMesh` for slots using our mod.** Evaluate the Core field directly instead of
  looping over mods. The current loop differs from stock collection:
  - it uses `GetComponentsInChildren<PQSMod>(true)`, which includes inactive-GameObject mods and ignores
    `modExpansionDisabled`
  - it drops grandchild mods (`BodyReskinner.cs:669-681`)
  - it skips `BuildVertexMapCoords`, so LandControl reads stale `sphere.sx/sy`

  For template stacks, a closer stock path is `pqs.GetSurfaceHeight(dir)` after `StartUpSphere`. That is public and
  uses the real filtered, sorted array and map coords (`PQS.cs:7356-7369`).
- **Ocean-slot radius.** `ApplyPqs` sets only the root `pqs.radius` (`BodyReskinner.cs:552`). An ocean slot must also set
  the **ocean child PQS radius**.

---

## 4. Surface material

- **Fields [code].** `low/medium/high/ultraQualitySurfaceMaterial`, `surfaceMaterial`, `fallbackMaterial`,
  `materialsForUpdates` (`PQS.cs:189-201`).
- **Selection [code].** `ApplyTerrainShaderSettings` (`PQS.cs:836-987`):
  - It forces `fallbackMaterial` if `SystemInfo.graphicsShaderLevel < 30` or `PLANET_FORCE_SHADER_MODEL_2_0`
    (`:838-877`).
  - Otherwise it walks ultra→high→medium→low from `TERRAIN_SHADER_QUALITY`, takes the first non-null, and falls back
    to the existing `surfaceMaterial`, then `fallbackMaterial` (`:880-963`).
  - **Then it clones it**: `new Material(surfaceMaterial)` plus `CopyKeywordsFrom` (`:970-984`), unless
    `DEBUG_UseSharedMaterial`.
  - It runs from `PQS.Start` (`:741`) and on settings changes in the SETTINGS scene (`:988-1006`). It does not run on
    `RebuildSphere`.
- **Assignment [code].** `AssignQuad` gives each quad `sharedMaterial = surfaceMaterial` (`:1719-1738`). So editing the
  slot's `pqs.surfaceMaterial` changes all its quads at once.
- **Per-slot tint: yes, with care [derived].**
  - `pqs.surfaceMaterial` is already a per-PQS clone. But the four quality fields are **references shared with the
    template** (clones share assets, research 01 §6), and a settings change re-clones from them, discarding our edits.
  - Robust recipe:
    1. Once per slot, `Instantiate` each non-null quality material.
    2. Assign the copies to the slot's quality fields and edit them (tint, or `SetTexture`).
    3. Call `pqs.ApplyTerrainShaderSettings()` and destroy the previous `surfaceMaterial` clone.
    4. `RebuildSphere`.
  - `CBT.planetFade` writes its fade float into `pqs.surfaceMaterial` every update (`PQSMod_CelestialBodyTransform.cs:124-142`,
    `202-209`). It reads the field live, so a swapped material keeps fading.
- **What the PQS feeds the shader [code]:**
  - Mesh channels:
    - vertices
    - normals (custom or sphere)
    - `colors` = `vertColor` (`PQS.cs:5126-5129`)
    - UV.xy / UV2.x = planet-relative position, UV2.y = slope = 1 − dot(normal, up) (`PQSMod_UVPlanetRelativePosition.cs:12-33`)
    - UV3 = altitude/ocean-depth ratio (`PQSMod_AltitudeUV.cs:25-64`)
  - Globals:
    - `_sunLightDirection` (`PQSMod_MaterialSetDirection.cs:30-46`)
    - `_globalDensity, _heightFallOff, _atmosphereDepth, _cameraAltitude, _heightDensityAtViewer` (`PQSMod_AerialPerspectiveMaterial.cs:29-75`)
    - `_floatingOriginOffset` (`FloatingOrigin.cs:162`, cf. M1 Bug 8)
  - The fade float name comes from `planetFade.fadeFloatName` (default `"_FadeAltitude"`, `PQSMod_CelestialBodyTransform.cs:354-364`).
  - LandControl and AltitudeAlpha both write **normalised altitude into `vertColor.a`** (`PQSLandControl.cs:1541`,
    `PQSMod_AltitudeAlpha.cs:22-43`). That strongly suggests the stock terrain shaders blend height bands on vertex alpha
    and pick the steep texture on UV2.y. **The shader side is UNVERIFIED.**
- **Shader names and per-texture property names are not in code** (they live in asset bundles). **UNVERIFIED.**
  Research 01 lists Kopernicus' `PQSProjectionFallback` for `fallbackMaterial`.
- **Looks per kind [derived].** Large-scale colour = our `vertColor.rgb`. Altitude-band blend = our `vertColor.a`
  (normalised height). Slope texture comes for free via UV2. The template's detail textures stay. Choose templates by
  kind so the detail textures fit:
  - **Rocky** and **Moon**: Duna/Dres/Mun-class templates with grey or brown vertex colours.
  - **Ice** and **IcyMoon**: Eeloo/Vall-class templates with white or blue colours.
  - **Lava**: dark basalt colours on a Moho-class template. **Glow needs emission, and the stock terrain shader probably
    has none (UNVERIFIED).** A real lava glow is a P5 shader-bundle item.
  - **Ocean floor**: colours below sea level, seen through the ocean shader near shores.

## 5. Oceans

- **Two independent parts [code].**
  - **Physics and gameplay = `CelestialBody.ocean` plus fields** (`CelestialBody.cs:59-109`: `oceanFogPQSDepth`, fog
    colours and densities, `oceanDensity`, AFG and sun lerps). Readers:
    - buoyancy and `WaterContact` (`FlightIntegrator.cs:6171`, `6787`)
    - splashed state via `WaterContact` (`Vessel.cs:1778-1832`)
    - intakes and engines (`ModuleResourceIntake.cs:486`, `ModuleEngines.cs:3408`), EVA (`KerbalEVA.cs:9072`, `19646`)
    - underwater fog, which reads the fields live (`UnderwaterFog.cs:281`, `374`, `546-679`)
    - contracts and waypoints (`FinePrint/*`, `Contracts.Templates/*`, ~25 sites)

    The flag can change at runtime. But `CelestialBody.Start` copies ocean values **once** into the AFG
    (`CelestialBody.cs:854-871`) and `PQSMod_AltitudeUV.oceanDepth` (`:890-894`), so re-apply those by hand.
  - **Visual = a child PQS** under the planet PQS (preset names `KerbinOcean`, `EveOcean`, `LaytheOcean`,
    `PQSCache.cs:621-631`). It has its own `surfaceMaterial` and mods. `OceanFX` drives `_WaterTex/_WaterTex1/_Mix/_SpecColor`
    (`PQSMod_OceanFX.cs:67-154`). Its mods are excluded from the planet stack (`PQS.cs:4654`). It is started, reset and
    shown only through the parent's `ChildSpheres` (`:1200-1216`, `:1335-1338`, `:2221-2224`, `:2266-2269`, `:2331-2334`).
    `ForceStart`/`ResetAndWait` ignore child spheres (`:1363-1410`).
- **`mapOcean`, `mapOceanHeight`, `mapOceanColor` (`PQS.cs:262-266`) have no reader in Assembly-CSharp.**
  `PQS.CreateMaps(width, maxHeight, hasOcean, oceanHeight, oceanColor)` (`:1566-1713`) takes them as *arguments*:
  land pixels get alpha 0 and ocean pixels get `oceanColor` with alpha 1. Nothing in game calls it. `mapOcean` is
  metadata, read by our `BuildScaledMesh` (`BodyReskinner.cs:703`) and by external tools.
- **Adding or removing an ocean sphere at runtime: possible but fragile [code].**
  - `ChildSpheres` caches `GetComponentsInChildren<PQS>()` (active only) **once and never invalidates it**
    (`PQS.cs:610-633`). A new ocean is invisible to the parent unless we null the private `_childSpheres` by
    reflection. A deactivated ocean is still started by the parent (`StartCoroutine` on an inactive object errors).
  - Child `isDisabled` does not stick: the parent's `StartSphere` clears it (`:1156`).
  - Also needed:
    - CBT `planetFade.secondaryRenderers`/`secondaryFades`, cached in `AltitudeFade.Setup` (`PQSMod_CelestialBodyTransform.cs:233-310`)
    - the preset lookup by GameObject name (Bug 7's prefix must also map `PGSlotNNOcean`)
    - the ocean radius
- **Recommendation.**
  - Ocean presence is a **slot archetype**: Ocean-kind planets go only to slots cloned from an ocean template.
    **Laythe** has no KSC, unlike Kerbin.
  - For a non-ocean body on an ocean slot: set `ocean = false`, keep all terrain above sea level, and sink the ocean
    sphere's radius well below the minimum terrain. That is cheap and stays hidden behind opaque terrain (UNVERIFIED
    visually).
  - Size the pool's ocean-slot count from the generator's distribution.

## 6. Biomes

- `CBAttributeMapSO : MapSO : ScriptableObject` (`CBAttributeMapSO.cs:6`, `MapSO.cs:5`).
  - `MapAttribute {mapColor, name, localizationTag, displayname, value, notNear}` (`:9-40`).
  - **`public virtual MapAttribute GetAtt(double lat, double lon)`** takes radians and maps lat/lon to texture x/y before
    sampling (`:217-359`).
  - `GetPixelColor(double,double)` is an override (`:76-215`). `MapSO` exposes virtual `CompileToTexture`, `GetPixel*`,
    `ConstructBilinearCoords` (`MapSO.cs:778-1437`).
- **A procedural subclass is viable [code].** Create it with `ScriptableObject.CreateInstance` and override `GetAtt` to
  map (lat, lon) → direction → Core biome classifier.
  - Every lat/lon reader goes through `GetAtt`:
    - `ScienceUtil.GetExperimentBiome(Localized)` (degrees→radians, `ScienceUtil.cs:118-159`), used by experiments and
      ROC placement (`PQSROCControl.cs:195`)
    - `ResourceUtilities.GetBiome` (`ResourceUtilities.cs:15-19`), used by `ResourceMap`, `ModuleResourceScanner`,
      `ModuleGPS`, `ModuleBiomeScanner`, KerbNet
    - the contract parameters `ReachBiome`/`ReachFlightEnvelope`
      (`Contracts.Parameters/ReachBiome.cs:233`, `ReachFlightEnvelope.cs:787`). **These pass degrees, a stock bug, so
      expect odd matches.**
  - **But several readers use `Attributes[]` directly**, so it must list real biomes:
    - `GetBiomedisplayName` (`ScienceUtil.cs:1811-1860`)
    - R&D archives (`ResearchAndDevelopment.cs:1930-1961`, `2099-2130`, which strip spaces from names)
    - `ResourceCache` per-biome summaries (`ResourceCache.cs:277-291`)
    - `ROCManager.ValidCBBiome` (`ROCManager.cs:632-640`)
    - the mission editor
  - The debug "biomes visible" cheat and the mission editor call `CompileToTexture()`
    (`BiomesVisibleInMap.cs:108`, `GAPCelestialBodyState_Biomes.cs:85`). Override it to return a small generated
    texture.
  - `FormatLocalizationTags` runs only in `CelestialBody.Awake` (`CelestialBody.cs:744-756`), so fill `displayname`
    yourself. `localizationTag` = the plain name is fine.
  - The vessel's landed readout uses `landedAt`/`displaylandedAt` set elsewhere. The experiment fallback is
    `GetExperimentBiome` (`ModuleScienceExperiment.cs:2289-2320`).
- **Determinism.** Biome is gameplay data: science subject IDs carry the biome name. Use `DetMath` trig for lat/lon →
  dir, and the same Core field as the terrain.

## 7. Colliders and scatter on a re-skinned body

- **Colliders [code].**
  - `QuadMeshColliders.OnSetup`: `minLevel = sphere.maxLevel − |maxLevelOffset|` (`:17-20`).
  - `OnQuadBuilt` adds or enables a `MeshCollider` with `sharedMesh = quad.mesh` and `sharedMaterial = physicsMaterial`
    (`:22-57`). `OnQuadDestroy` clears it (`:59-80`).
  - So collision is **exactly the rendered mesh** built from our heights, and only at max level.
  - `maxLevel` comes from the preset by GameObject name in `StartSphere`, before `SetupMods` (`PQS.cs:1099-1131`), which
    is why Bug 7 mattered.
  - Root quads are the 6 cube faces at subdivision 0 (`PQS.cs:1842-1930`). With 14 segments per quad, the max-level
    vertex spacing ≈ πR / (2·2^L·14) [derived]. That is about **70 m** for Duna at L=9, and it grows with the re-skin
    ratio unless `maxLevel` grows by log2(ratio). For example, the Bug-7 prefix could return a per-slot preset.
  - Relief at wavelengths below ~4× the spacing makes `GetSurfaceHeight` (the exact function) disagree with the
    linearly interpolated collider. That affects landed placement on load, so band-limit high octaves or keep their
    amplitude small.
  - The physic material is a shared asset reference; don't mutate it.
- **Scatter [code].**
  - LandControl scatter is visual only: `PQSMod_LandClassScatterQuad` has only a MeshFilter and MeshRenderer
    (`:6-24`). There is no collider anywhere in `PQSLandControl.cs`.
  - Density comes from the template's land classes, normalised by `vHeightMax` (`PQSLandControl.cs:1226`, `1431-1481`).
    A rescaled relief puts the template's classes and rocks in the wrong places.
  - Placement is seeded by `seed + quad.gameObject.name.GetHashCode_Net35()` (`:464`) and drawn with
    `UnityEngine.Random.InitState`/`Range` (`:647-697`). That is deterministic, but it **clobbers global `Random`
    during quad builds**.
  - The scatter level is `minLevel = |maxLevelOffset| + sphere.maxLevel` (`:301`).
  - `OnSphereReset` → `SphereInactive` destroys the cached scatter objects (`:1628-1646`, `:378-409`), so rebuilds don't
    leak them.
  - **P3: disable LandControl.** Later, scatter could be re-enabled by configuring LandControl ourselves (one land class
    per kind, no height or colour alteration, our mod at higher order).
- **Breaking Ground ROCs** match `celestialBody.name` (`PQSROCControl.cs:219`), so none appear on slots. That is fine.

## 8. Cost

- **Grid [code].** `cacheSideVertCount = 15` by default (`PQS.cs:402`), giving **225 vertices per quad**
  (`:3046`). `settings.cfg` `TERRAIN/PQS/vertCount` can override it (`PQSCache.cs:549-560`, `PQS.cs:2992-3037`); the
  actual value is UNVERIFIED.
- **Per quad, on the main thread [code]:** 225 × (all height callbacks + all colour callbacks), then mesh assignment and
  bounds, normals (+ edge normal stitching with custom normals, `:2797-2808`), `OnQuadBuilt` (collider cook at max
  level).
  - `PQ.Subdivide` builds 4 children at once and calls `GetSurfaceHeight` for each centre (`PQ.cs:1025`).
- **Frame budget [code].** `UpdateQuads` sets `maxFrameEnd = now + maxFrameTime` (`PQS.cs:2743`). `PQ.UpdateSubdivision`
  stops subdividing once out of time (`PQ.cs:456`, `499`, `590`), but one subdivision is atomic.
  - `maxFrameTime` defaults to 0.1 s in `Reset` (`PQS.cs:642`). The real prefab values are UNVERIFIED.
  - Sphere activation runs `UpdateQuadsInit` to convergence in one go (`:2652-2718`). That is the scene-start hitch.
- **Measured (M1 §6).** Duna's height-only stack over the 16,131-vertex scaled mesh took 122 ms warm, 267 ms cold.
  That is **≈ 7.6 µs per vertex**, an upper bound because it includes the mesh recalculations. A Duna quad is therefore
  ≈ 1.7 ms of height alone, before colour (LandControl) and normals. A 2048×1024 full-stack export would be ≥ 16 s, which
  confirms research 05 §6's "too slow for live entry".
- **Budget for our mod [derived].**
  - Aim for **≤ 2 µs per vertex, height and colour together** (≈ 0.45 ms per quad, ≈ 1.8 ms per subdivision), about 4×
    cheaper than Duna's stack. That keeps pop-in no worse than stock, and max-level colliders arriving in time on fast
    descents.
  - Under Mono that is roughly 12–20 octaves of 3D gradient noise in total (assuming ~100–150 ns per octave;
    UNVERIFIED, measure it).
  - A craters field must use a 3×3×3 cell search, not LibNoise's 5×5×5.
  - Compute shared intermediates once in `OnVertexBuildHeight` and reuse them in `OnVertexBuild` (§3.3 guard).
  - No virtual calls or interfaces in the inner loop, no allocation, no `Math.Pow/Exp/Sin`.
- **Non-reentrancy [code].** See §3.3. Everything PQS touches is main-thread and single-quad-at-a-time. Rebuilding pool
  spheres *in sequence* is fine. Nothing per body lives in the statics: `subdivisionThresholds`, `collapseThresholds`
  and `quadCounts` are per-instance arrays rebuilt by every `StartSphere` (`:1132-1138`). The vertex caches are global
  and built once (`:663-680`, `PQSCache.cs:802-819`).

---

## 9. UNVERIFIED items in research 01 / 05 (my area)

| Item | Verdict | Evidence |
|---|---|---|
| 05 §4.3: how `Simplex.perm` is filled (System.Random?) | **Contradicted**: `UnityEngine.Random.InitState` + `Range(0,255)` into a static table | `Simplex.cs:155-205` |
| 05 §10: how stock LibNoise is seeded | **Answered**: `Seed+octave` in an integer hash, no RNG | `Perlin.cs:104`, `GradientNoiseBasis.cs:226-237` |
| 05 §4.3: `Simplex(int seed, double octaves, double persistence, double frequency)`, `perm[512]` | **Confirmed** | `Simplex.cs:191-205` |
| 05 §4.4: stock heights use transcendentals | **Partly contradicted**: noise has none; they enter via `Asin` map coords, native curves, ridged setup `Pow` | §2.3 |
| 05 §5: static PQS caches; sequential rebuilds safe; do caches need a reset between hand-offs? | **Confirmed safe in sequence; no reset needed** (caches global, per-body arrays per instance) | `PQS.cs:402-536`, `1132-1151`, `3041-3195` |
| 05 §5: `ResetSphere` → `ResetLaunchsitePlacementRender` forces LandControl flags | **Confirmed**, and it also forces AerialPerspective on and restores `maxFrameTime` | `PQS.cs:1351`, `1523-1557` |
| 05 §5: runtime mod creation needs `LOCAL_SPACE` layer | **Not needed** for non-rendering mods; quads use the PQS GameObject layer | `PQS.cs:1780` |
| 05 §5: quad grid is `cacheSideVertCount²`, builder non-reentrant | **Confirmed** (225 by default; settings can override) | `PQS.cs:402`, `3046`, `484` |
| 05 §4.2: `UnityEngine.Random` main-thread status | **Not needed** (not probed): P3 uses neither stock Simplex nor scatter | `Simplex.cs:159`, `PQSLandControl.cs:650` |
| 05 §6: Kopernicus exporter speed "UNVERIFIED" | **Confirmed slow** by M1 numbers (≥ 16 s for 2K) | m1-results §6 |
| 05 §10: can a pooled PQS swap its mod set without leaking? | **Partly answered**: SetupMods rebuilds the array each start; LandControl frees scatter on reset; reuse mod GameObjects. Coroutine leak covered by KSPCF | `PQS.cs:4470-4611`, `PQSLandControl.cs:1628-1646` |
| 01 §2.4/§5: procedural `GetAtt` subclass viable | **Confirmed**, with the `Attributes[]`/`displayname`/`CompileToTexture` caveats | §6 |
| 01 §3.3: "Whatever else Start/Awake set up" (terrain part) | **Partly answered**: Awake sets `pqsController` and biome display names; Start sets ocean AFG fields, `AltitudeUV.oceanDepth`, `pqsSurfaceObjects` | `CelestialBody.cs:715-904` |
| 01 §3.3: quads clone the material when `useSharedMaterial == false` | **Confirmed** | `PQS.cs:1719-1738`, `4794` |
| 01 §1: material slots collapse to `TERRAIN_SHADER_QUALITY` | **Confirmed**, plus the fallback chain and the per-PQS clone | `PQS.cs:836-987` |
| 01 §7.6: only ocean bodies have a QuadMeshColliders `physicsMaterial` | **Contradicted** (§10): Laythe, Moho and Kerbin use `Ground`; Duna, Ike, Mun and Eeloo have none (null = default) | `PQSMod_QuadMeshColliders.cs:56`, §10 |
| 01 §2.2: mod orders (CBT 10, QMC 100, UVPlanetRelativePosition 999999) | **Partly contradicted** (§10): CBT 0, QMC 100 (Laythe 103), UVPlanetRelativePosition 999999 | §10 |
| Terrain shader names and properties; ocean shader properties | **Answered for terrain** (§10); the ocean shader was not dumped | §10 |

**In-game probes for P3.** Items 1–3 ran in P3 step 0 (§10); 5 is not needed; 4 and 6 belong to step 4.
1. For each template PQS, and its ocean child, log every mod's type, `order`, `modEnabled` and key fields.
2. Log `maxFrameTime`, `maxLevel`, and `PQS.cacheVertCount`.
3. Dump `surfaceMaterial.shader.name` and every property, with `Shader.GetPropertyCount/GetPropertyName/GetPropertyType`
   (available since Unity 2019.3).
4. Time our mod: a Stopwatch from `OnQuadPreBuild` to `OnQuadBuilt` gives µs per quad.
5. Check whether `UnityEngine.Random` throws off the main thread.
6. Check the sunk-ocean trick visually.

---

## 10. Step 0 results (in game, 2026-11-30)

Measured on the Almost-Stock install with the dev route `/probe-templates` (`src/ProceduralGalaxies/Dev/TemplateProbe.cs`),
in the Tracking Station, terrain shader quality 3, shader level 50.

**Grid and budgets.**
- `PQS.cacheSideVertCount` 15, `cacheVertCount` 225: 225 vertices per quad, with no settings override on this install.
- `maxFrameTime` (and `savemaxFrameTime`): 0.075 s on Duna, Laythe, Moho, Eeloo and Kerbin; 0.08 s on Ike and Mun.

**`maxLevel` and max-level vertex spacing** (πR / (2·2^L·14)):

| Body | `maxLevel` | Spacing |
|---|---|---|
| Duna | 9 | 70 m |
| Laythe | 10 | 55 m |
| Ike | 7 | 114 m |
| Mun | 9 | 44 m |
| Eeloo | 9 | 46 m |
| Moho | 9 | 55 m |
| Kerbin | 10 | 66 m |

`minLevel` is 2 everywhere.

**Mod stacks** (order, type, GameObject). Every mod listed is enabled unless marked OFF.

| Duna | Laythe | LaytheOcean (child PQS) | Ike |
|---|---|---|---|
| 0 CelestialBodyTransform | 0 CelestialBodyTransform | 100 AerialPerspectiveMaterial | 0 CelestialBodyTransform |
| 10 VertexHeightMap | 20 VertexSimplexHeightMap | 100 UVPlanetRelativePosition | 10 VertexSimplexHeightAbsolute |
| 12 VertexSimplexHeightAbsolute | 21 VertexHeightNoise | 100 OceanFX | 19 VertexHeightNoise |
| 13–15 VertexHeightNoiseVertHeightCurve2 ×3 | 30 VertexHeightNoiseVertHeight | 1000 **RemoveQuadMap** | 20 VertexSimplexHeight |
| 100 AerialPerspectiveMaterial | 99 VertexHeightMap | | 99 VertexColorMap |
| 100 QuadMeshColliders | 100 LandControl | | 100 UVPlanetRelativePosition |
| 100 PQSROCControl | 100 PQSROCControl | | 100 VertexSimplexNoiseColor |
| 100 PQSCity ×4 (Face, MSL, Randolith, Anniversary4) | 100 PQSCity ×2 (Randolith, Anniversary7) | | 100 QuadMeshColliders |
| 8000 MapDecal (Pyramid), 8001 PQSCity (Pyramid) | 101 AerialPerspectiveMaterial | | 100 PQSROCControl |
| 999999 UVPlanetRelativePosition | 102 MaterialSetDirection | | 100 PQSCity ×2 (Randolith, Anniversary5) |
| 9999991 LandControl | 103 QuadMeshColliders | | 999999 LandControl (Scatter) |
| 9999992 VertexSimplexNoiseColor | 9999 QuadEnhanceCoast | | 999999999 AltitudeAlpha |
| 9999993 VertexColorMapBlend | 999999 UVPlanetRelativePosition | | |
| 999999999 AltitudeAlpha (depth 11 500 m) | 999999999 AltitudeAlpha (OFF) | | |
| | 2147483647 AltitudeUV | | |

The pool slot `PGSlot01` has exactly Duna's stack.

Consequences:
- **Anomalies.** Duna's 5 anomalies (`PQSCity` and the Pyramid `MapDecal`) are on the slot, as research 16 found.
- **New: `PQSMod_RemoveQuadMap` on Laythe's ocean.** It removes ocean quads wherever Laythe's own map has land. An ocean
  slot must disable it, or the generated sea gets holes shaped like Laythe's continents.
- **Mods writing `vertColor.a`.** `AltitudeAlpha` normalises by a fixed 11 500 m depth on Duna. We write alpha
  ourselves, so it goes on the disable list with the colour mods.
- **Map-based mods.** Duna's colours also come from a map (`VertexColorMapBlend`, `duna_coloraddition`), not only from
  LandControl.
- **Equal orders.** Many mods share order 100, which is the unstable-sort case in §1.3. Our mod needs a unique order;
  50 sits between the transform (0) and the order-100 group.

**Colliders.**
- `QuadMeshColliders.maxLevelOffset` is 0 everywhere.
- `physicsMaterial` is `Ground` on Laythe, Moho and Kerbin, and null on Duna, Ike, Mun and Eeloo.

**CBT.** Duna's `deactivateAltitude` is 120 000 m. Check whether the re-skin scales it with the radius (step 4).

**Terrain materials.**

| Quality slot | Duna | Laythe |
|---|---|---|
| high (also the active `surfaceMaterial`) | `Terrain/PQS/PQS Triplanar Zoom Rotation` | same |
| medium | `Terrain/PQS/PQS Main - Optimised With Fast Blend` | same |
| low | `Terrain/PQS/PQS Main - Optimised` | same |
| ultra | null | null |
| fallback | `Terrain/PQS/Sphere Projection SURFACE QUAD (Fallback)` | same |

- **Keywords:** `AERIAL_ON/OFF`, `HIGH_TEXTURING_ON/OFF`, `LOW_TEXTURING_ON/OFF` and `STEEP_TEXTURING_ON/OFF`.
- **Duna's high-quality properties:**
  - `_lowTex`, `_midTex` (with `_midBumpMap`) and `_highTex` (null on Duna), each with its own tiling (38 000);
  - `_lowStart` 0, `_lowEnd` 0.3, `_highStart` 1, `_highEnd` 1;
  - `_steepTex` and `_steepBumpMap`, with `_steepPower` 1.2, `_steepTexStart` 12 500, `_steepTexEnd` 36 500 and
    tilings 100 and 1000;
  - `_tintColor`, `_saturation` 1.1, `_contrast` 1, `_albedoBrightness` 1.6 and `_specularColor`;
  - `_globalDensity`, `_fogColorRamp` (`desert_atmogradient`), `_PlanetOpacity` and `_oceanFogDistance`.
- **Reading of the bands (not verified in the shader source):** vertex alpha picks the low, mid and high bands through
  `_lowStart/_lowEnd/_highStart/_highEnd`, as the mods writing normalised altitude into alpha suggested (§4). The steep
  texture follows slope, faded by the start and end values (probably camera distances).
- The detail textures are Duna's own (`Duna Floor`, `Duna Cliff`, `Duna Boulder`), 1024×1024 DXT5.

**Coordinate frame.**
- The PQS transform and the body transform agree: the angle between them is 0 on every body.
- **Stock lat/lon in the body's local frame:**
  - (0°, 0°) → +x;
  - (0°, 90°) → +z;
  - the north pole → +y.

  So lat = asin(y) and lon = atan2(z, x).
- **PQS map coordinates** (`BuildVertexMapCoords`, `PQS.cs:5042-5109`):
  - latitude = asin(y);
  - longitude = atan2(x, z), from asin and π − asin;
  - u = longitude/2π and v = 0.5 + latitude/π.

  This is exactly the scaled-mesh UV layout (research 16 §10). Map-based terrain and scaled textures share one mapping,
  and it runs opposite to stock longitude: u = (90° − lon)/360.
