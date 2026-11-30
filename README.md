# KSP-ProceduralGalaxies

A standalone (no Kopernicus) mod for Kerbal Space Program 1.12.5 that generates an entire galaxy from a seed.

**Status:** research complete — start with [`docs/research/00-SUMMARY.md`](docs/research/00-SUMMARY.md). Next milestone: M1 pool spike.

## Planned concept
- Galaxy exists as seeded, hierarchical data (galaxy → sectors → star systems → bodies), generated on background threads.
- Only the current star system is materialized as real KSP bodies, using a fixed pool of placeholder bodies that keeps save files stable.
- Distance-based LOD: distant regions render as nebula clouds, nearer ones resolve into individual selectable stars.
- Star and body lists with live orbital values; favorites and renames are stored as edits on top of the seed.
