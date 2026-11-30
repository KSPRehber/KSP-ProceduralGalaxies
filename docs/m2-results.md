# M2 results: ProxyStar light, heat and solar power (2026-11-30)

Plan: `docs/m2-plan.md`. Research: 11 (lights and the active star), 12 (flux and heat), 13 (solar panels), 14 (home
side effects). Code: `src/ProceduralGalaxies/Stars/`. All tests ran in game through the KSP Agent Bridge, on the
Almost-Stock test install.

**Exit criteria met:**
- A vessel in the ProxyStar system gets flux, heating and solar power from the ProxyStar, and no light from Kerbol.
- The ProxyStar distance is chosen from measured numbers: it stays at 1e13 m.

Values a person must judge (how bright and what colour a star looks) are marked as taste values below.

## What was built
- **Active star** (`ActiveStar.cs`).
  - A vessel's star is the first `isStar` body up its main body's parent chain. The scene star is the active vessel's.
  - `FlightIntegrator.sunBody` is set per vessel, from the integrator's own cached `currentMainBody`.
  - `PhysicsGlobals.solarLuminosity` gets the scene star's `LuminosityW`, through a `CalculateValues` postfix.
    `SolarLuminosityAtHome` stays 1360, because panels divide by it.
  - SUN-mode deployable parts are re-pointed after `OnStart` and on every switch. `Sun.sun` and `SunFlare.sun` follow
    the scene star.
  - It re-applies on vessel change, SOI change, flight ready, and whenever the scene star changes.
  - `PhysicsSettings.starPhysics` (default on) turns it off. Dev tools can toggle it at runtime.
- **Star light** (`StarLight.cs`).
  - Light intensity follows the flux at the vessel relative to Kerbin's, as (ratio)^0.25 clamped to 0.3–1.5.
  - The colour is the star's blackbody colour, halfway from white.
  - The flare `AU` is scaled by √(L / L_Kerbol).
  - Kerbol's values are captured once and restored exactly.
  - `Sun.GetLocalTimeAtPosition` (warp to next morning) and `AtmosphereFromGround.UpdateAtmosphere` (dawn glow) use
    the body's own star.
- **Home guards** (`HomeSystemGuards.cs`). Pool bodies are kept out of six places:
  - solar extents;
  - Sentinel brackets;
  - the bodies-progress lists and the `Contract.GetBodies*` helpers that contracts pick targets from;
  - "next unreached";
  - Kerbol's children for the Grand Tour.

  Several of these leaked even while the slots were hidden.

## Measurements
Test system A's star is a brown dwarf (0.015 M☉, L = 4.65e17 W in KSP scale). Its planet orbits at 3.64e8 m.

| | M2 on | M2 off (stock) |
|---|---|---|
| Light and flare point at | ProxyStar | Kerbol (1e13 m away) |
| `sunBody` | ProxyStar | Kerbol |
| Flux in sunlight | 0.318–0.320 W/m² (stock's L / 4π(d − R)² = 0.322) | 0 to 0.0025 W/m² |
| Flux in the planet's shadow | 0 | 0 |
| Panel output / (chargeRate × cos angle) | flux / 1360 × cold-panel efficiency (2.4–2.5e-4) | ~1.85e-6 |
| Light intensity / colour | 0.27 (at the 0.3 floor) / (1, 0.56, 0.50) | 0.9 / white |
| Flare `AU` | 5.2e6 (√L scaling) | 1.36e10 |
| At Kerbin | identical to off | stock |

**Home guards with system A shown, off → on:**
- Solar extents: 1e13 → 1.135e11 (Eeloo).
- Sentinel bracket at 1e11 m: Eeloo / PGSlot00 → none.
- `ChildrenOf(Sun)`, "next unreached" and flyby-complete lists: they lose PGSlot00 and PGSlot01.

**Distance sweep.** Fresh save per distance; materialize; orbit; map view; land; main-menu reload; return to the Space
Center.

| D | ProxyStar SOI | Planet scaled position (float step) | Flux | Landed / reloaded | Origin corrections | Exceptions |
|---|---|---|---|---|---|---|
| 1e12 m | 4e11 m | 136 units (9 cm) | 0.3115 | 0.84 / 0.82 m, 26/26 parts | 17–45 km | 0 |
| 1e13 m | 4e12 m | 136 units (9 cm) | 0.3115 | 0.84 / 0.81 m, 26/26 parts | 55–920 km | 0 |
| 1e14 m | 4e12 m | 136 units (9 cm) | 0.3115 | 0.84 / 0.82 m, 26/26 parts | 1 000–4 005 km | 0 |

In every case, scaled space re-centres near the vessel: the pool planet sat 136 scaled units from the camera, with a
9 cm float step. The precise floating origin absorbs the distance. The Space Center renders correctly after a 4 005 km
correction, and map view orbit lines are clean.

**Why 1e13 m:**
- 1e12 m limits the ProxyStar's SOI to 4e11 m, which would clip large generated systems.
- 1e14 m gains nothing and makes the origin corrections 4 000 km, leaning harder on the correction code.

`PG_PROXY_DISTANCE` stays as a test override.

## Bugs found and fixed on the way
1. **Crash right after a teleport.** `GetAtmoThermalStats` threw in the frame after a teleport from Kerbin: the
   FlightIntegrator's cached body was still Kerbin while `vessel.mainBody` was already the pool planet. The star now
   comes from the integrator's own cached body.
2. **Brown-dwarf light was magenta.** `StarColor.For` styles brown dwarfs magenta for the map. Lighting now uses the
   blackbody colour.
3. **The star toggle left `sunBody` stale.** Turning star physics off left `sunBody` on the ProxyStar until the next
   Setup. `ApplyScene` now resets it.

## Open (owner decisions or later phases)
- **Taste values.**
  - The light floor (0.3 of Kerbol's) makes brown-dwarf systems dim; this test system is one.
  - The exponent 0.25 and the 50% colour tint.
  - All are constants in `StarLight`.
- **Contracts in foreign systems.** The guards only stop home contracts from leaking outward.
- **Shared progress records.** Progress, World-First and crew XP are keyed by slot name, so every planet shown in a slot
  shares them (research 14).
- **Planet atmosphere temperature curves** come from the generator (P3); `solarDayLength` is still against Kerbol.
- **A bright test star.** The M1 test system's brown dwarf makes panel numbers tiny. The formula is verified, but a G
  or K star test would make the absolute numbers easier to read.
- **Binary stars.** They need a separate panel module (research 13, option c), deferred.
