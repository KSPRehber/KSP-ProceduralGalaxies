# P3 test plan: full pool, generated terrain and textures

Branch `feature/p3-materialization`. Built and tested in the cloud without KSP: Core tests, the Mono/.NET Framework
golden check (terrain heights are bit-identical there), and the plugin compiles against the KSP 1.12.5 libraries.
Everything below needs the game. New guesses about stock behaviour are marked `M1-VERIFY` in the code.

## What changed

- **Validation.** `SpecValidator` re-checks every mapped system against KSP's limits. `GoldenCheck --validate 4000`
  sweeps random systems; it found and the mapper now avoids two problems:
  - companion stars whose sphere of influence swallowed the primary (they become background stars);
  - atmospheres reaching the space threshold on small moons.
- **Pool: 44 slots, `poolVersion` 2.** One ProxyStar, one companion star (a Sun clone), 12 planets (Duna clones) and
  30 moons (Ike clones). The moon slots are spread 8, 8, 5, 4, 2, 1, 1, 1 over the planet slots; that keeps 99.99 % of
  moons across 20 000 mapped systems without re-parenting bodies. `SlotAssigner` puts the planet with the most moons on
  the slot with the most moon slots.
- **Terrain.** `TerrainModel` (Core) gives the height for any direction. Six styles follow the body type:
  cratered, icy cratered, weathered, oceanic, glacial and volcanic. `PGTerrainMod` feeds it to the PQS and colours
  vertices; the template's height and colour mods are switched off while it runs.
- **Map-view textures.** 1024×512 colour and normal maps built from the same terrain, put on the scaled material.
- **Saves.** Each solid body's `BODY` node gains a `SURFACE` node (style and colour inputs). Saves from before this
  have no `SURFACE` node and keep the template terrain.
- **`GeneratorVersion` 2.** The mapper's output changed, so the galaxy for every seed is different. Old test saves
  (`pgtest`, `pgtest2`) do not load the new pool layout anyway; make new ones.

To look at the terrain without the game:
```bash
dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -c Release -- --surfaces 0 420.0.0 0 5 out 512
```

## In-game checklist

1. **Startup with 44 slots.** Fresh start, no exceptions. Log: `Pool: prefab PGSlot00 … PGSlot43`, startup cost lines.
   Compare the PSystemSpawn → OnPSystemReady time with M1's 360–510 ms.
2. **Hidden slots soak** (repeat M1 §2 with 44 slots): every scene, map view, Tracking Station, a contract offer, an
   asteroid spawn, CommNet. Nothing should list `PGSlotNN` while parked.
3. **Materialize a system** with the debug window (it now picks the first system with a solid planet).
   - Log `Pool: PGSlotNN terrain mods switched off: … ; kept: …`. Check nothing that shapes terrain is in "kept".
   - Log `terrain <Style> relief … m` and `scaled textures 1024x512 in … ms`.
4. **Terrain in flight.** Land on a generated planet and a moon.
   - Surface matches the style (craters, ridges, flat shores on ocean worlds).
   - No seams, holes or cracks between terrain quads.
   - Vertex colours show (`M1-VERIFY` in `PGTerrainMod.OnVertexBuild`).
5. **Terrain lines up with the map view.** From orbit and in map view, big features (a large crater, a coastline)
   are in the same place on the PQS surface and the scaled texture. If they are mirrored or shifted by 90°, the axis
   or UV convention in `SurfaceMaps` is wrong (`M1-VERIFY` notes in `SurfaceMaps` and `PGTerrainMod`).
6. **Landed vessel round trip** (P3 exit test). Land, save, quit to the main menu, reload, then also reload on another
   machine if possible. The vessel must sit on the same ground: no sinking, no drop.
7. **Ocean worlds.** Planet slots have no ocean PQS, so an ocean world shows its seabed raised to sea level (logged).
   Decide whether to give some planet slots an ocean template (Laythe) in a later pool version.
8. **Companion star slot.** Find a system whose log does not say "shown as a background star" and materialize it:
   the second star shows, orbits the ProxyStar, and lighting still follows the ProxyStar (M2).
9. **Costs.** Swap time per slot (`timings … total=`), scaled texture time, memory over 20 swaps.
   If texture building is too slow on the main thread, move it to a worker ahead of the swap (PERF note in
   `BodyReskinner.ApplyScaledTextures`).

## Kill or pivot signals

- PQS ignores a mod added at injection → add `PGTerrainMod` at `OnPSystemReady` or re-run the PQS mod setup.
- Startup or memory too heavy with 44 slots → shrink the moon layout (30 → 20 keeps about 99.8 % of moons).
- Landed vessels move after a reload → find which height input differs (the golden file proves Core is stable).
