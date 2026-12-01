# Asteroids, comets, constellations, nebulae and remnants

Core-only generation (no KSP code yet), on branch `feature/celestial-objects`. None of it changes star or
system generation: every new generator uses its own hash streams, so `GeneratorVersion` stays 1 and the golden
file only gained sections. Rates and sizes marked UNVERIFIED in the code are gameplay values to tune in game.

## Asteroids and comets (`src/ProceduralGalaxies.Core/SmallBodies/`)

`SmallBodyGenerator` works on a generated `StarSystemData`.

- `Catalog(sys)`: the named small bodies of a system.
  - Asteroids in the inner belt (inside the first gas giant), the outer belt (outside the last giant) and the
    largest giant's L4/L5 Trojan points.
  - Each has a composition (stony, carbon-rich, metallic, icy; follows distance to the frost line), size, mass,
    albedo, rotation and orbit. The largest sizes scale with ∛(star mass).
  - Bodies big enough to be round are flagged `IsDwarfPlanet`. They are candidates for pool bodies later, not
    KSP asteroids.
  - Named comets: long-period (from 40–200 AU, any inclination) and short-period (aphelion near a giant beyond
    the frost line).
  - Each comet has a nucleus size and the distance inside which it grows a tail (`ActivityRadiusM`, where a dark
    nucleus reaches 200 K).
- `SpaceObject(sys, index, comet)`: an endless, index-addressed stream of unnamed objects for KSP to spawn as
  asteroid and comet vessels. Each has a group or family, a size class (asteroids A–E, comets A–F) and an orbit.
  The spawner asks for object N without generating 0..N−1.

Comet aphelia are capped at 200 AU real (`MaxCometAphelionM`), inside the ProxyStar's 4e12 m KSP sphere of
influence at the stock 0.0909 orbit scale.

Needs the PC:
- A spawner that turns `SpaceObjectData` into stock space objects through `DiscoverableObjectsUtil`
  (orbit scaled by `ScaleProfile.OrbitScale`).
- Removing those objects when the system is swapped out.
- Checking the stock comet size classes (marked `M1-VERIFY` on `SpaceObjectClass`).
- Showing the catalog in the System tab.

## Constellations (`src/ProceduralGalaxies.Core/MapData/Constellations.cs`)

`ConstellationMap.Build(visibleStars, galaxySeed)` takes a `VisibleStarList` (normally from the home system):
1. Picks anchor stars, brightest first, at least 18° apart. That gives about 75–80 per sky (the real sky has 88).
2. Gives every star to its nearest anchor.
3. Joins each region's brightest stars (up to 8) with a minimum spanning tree, sometimes closed into one loop.

Names and figures ("Dramo (the Kraken)") come from the galaxy seed and the anchor's address. Stars get
designations like "Beta Dramo". `Of(star)` and `At(direction)` say which constellation a star or point of the
sky is in. The figures keep their star IDs, so seen from another system the home constellations can be drawn
stretched and broken apart. These are display data: the input uses display maths, so they are not in the golden
file.

Needs the PC: line and label overlay in the map and sky renderer, and a toggle.

## Nebulae, supernova remnants and clusters (`src/ProceduralGalaxies.Core/DeepSky/`)

`DeepSkyGenerator(seed, parameters)`:

| Kind | Where | Notes |
|---|---|---|
| Supernova remnant | On a generated neutron star or black hole (rare) | Sedov–Taylor radius from age (300 yr–50 kyr); 70 % of neutron-star remnants have a pulsar |
| Planetary nebula | On a generated white dwarf (rare) | 0.2–2 ly shell |
| Emission nebula | Disc, mostly arms | 5–50 ly, red-pink |
| Reflection nebula | Disc, mostly arms | 1–8 ly, blue |
| Dark nebula | Disc, arms, rifts and core | 2–30 ly, opacity 0.4–0.95 |
| Open cluster | Disc | 50–1500 stars (visual only) |
| Globular cluster | One galaxy-wide list of 120–180 | Halo-like spread, 10–13 Gyr |

Around the solar-density test sector, a 17³-sector cube (~540 ly) holds about 10 of each nebula and remnant kind.
`Generate(sector)` evolves the sector's stars above 0.9 M☉, so call it on a worker thread. Objects can reach
`MaxRadiusLy` (200 ly) beyond their sector.

Needs the PC: sprites and shaders for the map, and linking remnants to their host system in the UI.

## Looking at the output

```bash
dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -- --system 0 420.0.0 0 10
```
```bash
dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -- --constellations 0 420.0.0
```
```bash
dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -- --deepsky 0 420.0.0 8
```
