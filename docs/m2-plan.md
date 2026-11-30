# M2 plan: ProxyStar light, heat and solar power

> **Status (2026-11-30): done.** Results in `docs/m2-results.md`. The ProxyStar distance stays 1e13 m.

M2 (00-SUMMARY §8): in a foreign system the ProxyStar is the light and heat source, and Kerbol gives none.

**Exit:** a vessel in the ProxyStar system gets correct electric charge (EC) and heating, with no light from Kerbol.
The ProxyStar distance (`PoolLayout.ProxyDistanceM`, now 1e13 m) is chosen from measured numbers.

This plan is built on three decompile studies of KSP 1.12.5, research 11–13. Each claim there cites file and line.
Where they disagree with research 06, they win: they read the game's code, while 06 read other mods'.

## What stock does today (measured or read in the code)
- **Light.**
  - `Sun.sun` and `SunFlare.sun` are public fields set once, to Kerbol, when the root body spawns.
  - The local, scaled-space, IVA, atmosphere and PQS lights, and the skybox, all follow the Sun's transform.
  - A vessel at the pool planet is lit by Kerbol, 1e13 m away. In M1 it rendered nearly black.
- **Heat and flux.**
  - `FlightIntegrator.sunBody` is `public static`. `Setup()` resets it to `Planetarium.fetch.Sun` (Kerbol) on every
    call, and `Setup()` runs again each frame while a vessel loads.
  - Flux is `PhysicsGlobals.SolarLuminosity / (4π d²)`, from a scaled-space raycast toward `sunBody`.
  - The private `solarLuminosity` is recomputed from Kerbin's live orbit in `PhysicsGlobals.CalculateValues()`, which
    runs on every `OnFlightGlobalsReady`.
- **Solar panels.**
  - `trackingBody` is set to `Planetarium.fetch.Sun` in every `ModuleDeployablePart.OnStart`.
  - Output is `chargeRate · cos(angle) · curves · vessel.solarFlux / PhysicsGlobals.SolarLuminosityAtHome`. Stock
    parts never use `powerCurve`.
  - At 1e13 m from Kerbol panels get about 1.85e-6 of nominal. Breaking Ground panels have no distance term and get
    full power from Kerbol.
- **Things that read Kerbol directly:**
  - `Sun.GetLocalTimeAtPosition` (time of day, warp-to-morning);
  - `AtmosphereFromGround.lightDot`;
  - the galaxy glare fade (`ScaledSun.Instance`);
  - `CelestialBody.solarDayLength` (computed against Kerbol).
- **`Planetarium.fetch.Sun` must stay Kerbol.** It is the root of the body update tree.

## Corrections to earlier plans
- **Do not write `PhysicsGlobals.SolarLuminosityAtHome` per star** (06 §3.1, `KspStarSpec.FluxAtReferenceWm2`).
  - Panels divide by it, so luminosity would cancel out and a dim star would charge panels like Kerbol at the same
    distance.
  - Keep it at 1360 W/m². Put the star's luminosity into the private `solarLuminosity` instead.
  - Fix the doc comment on `FluxAtReferenceWm2`. The value stays useful for display ("flux at Kerbin's distance").
- **Do not clone a second Sun** (00-SUMMARY C8).
  - A clone's `Awake` takes over `Sun.Instance` and `SunFlare.Instance`.
  - Stock re-enables the root's lights on every scene load.
  - Re-aiming the one stock Sun does the job: everything follows its transform.
- **`GetLocalTimeAtPosition` is not "keep on slot 0"** (06). It reads Kerbol and needs a prefix.
- **ModularFlightIntegrator 1.2.10 already has the pre/post flux hooks** that 06 said it lacks. M2 needs neither MFI nor
  a flux postfix for single stars.

## Design

### 1. Active star
- **Selection.** Walk `referenceBody` up from a body to the first `isStar` body; the root returns itself.
- **Two scopes:**
  - *The scene's active star* drives lights and flare. It is taken from the active vessel's main body in flight, and
    from the camera target in the map and Tracking Station.
  - *A vessel's star* drives that vessel's heating and panels: the ProxyStar only when it is an ancestor of the
    vessel's main body, else Kerbol.
- **The per-vessel rule is required.** With a `sunBody` that is not an ancestor of the vessel's main body, an
  atmosphere throws in `CelestialBody` thermal code. Unloaded vessels in the home system keep Kerbol.
- **Re-evaluation.** Re-check on vessel change, SOI change, map focus change, scene load, and swap/skin apply.

### 2. Lights
- **Switch.** Set `Sun.Instance.sun` and `SunFlare.Instance.sun` to the active star.
- **Brightness and colour.**
  - Set `scaledSunLight.intensity` (protected; the local and IVA lights copy it every frame) and the colours from the
    star's temperature.
  - Set `SunFlare.AU` scaled by √luminosity for flare brightness.
  - Optionally set `DynamicAmbientLight.vacuumAmbientColor`.
- **Restoring home.** Capture Kerbol's values once at startup and restore them exactly when switching home.
- **Prefixes:**
  - `Sun.GetLocalTimeAtPosition` and `AtmosphereFromGround.SetMaterial`: use the active star.
  - `LineOfSightToSun`: optional.
  - Glare fade: cosmetic, later.
- **Risk.** The flare hides when its ray crosses a scaled body with `localScale.x` between 1 and 3. The ProxyStar's own
  scaled body is not excluded, so check flare visibility for every generated star size.

### 3. Flux and heat
- **`sunBody`.**
  - Postfix on `FlightIntegrator.Setup` and prefix on `FlightIntegrator.ThermoPrecalculate`.
  - Both set `FlightIntegrator.sunBody` to the vessel's star by the rule in §1, because it is static and shared by all
    vessels.
- **Luminosity.**
  - Postfix on `PhysicsGlobals.CalculateValues`: `solarLuminosity` = the active star's `LuminosityW`, floored at
    1e-13. Use `Kerbol` at home.
  - Call `CalculateValues` again on each switch.
  - Not an `OnFlightGlobalsReady` handler: `EventData.Fire` runs handlers newest first, so stock would overwrite it.
- **No flux postfix.** Stock then computes flux, occlusion, atmospheric loss, planet IR and albedo, and
  latitude/season temperature offsets from the ProxyStar, and Kerbol gives exactly zero.
- **Planet atmospheres.** Temperature curves ignore luminosity but use the star's direction and the parent orbit.
  Curves have no cache. The generator writes them (P3); M2 calls `SetupConstants()` after a re-skin if needed.
- **Optional:** a `CBUpdate` postfix for `solarDayLength`.

### 4. Solar panels
- **Approach.** Retarget stock panels (research 13, option a).
  - For every `ModuleDeployablePart` in `TrackingMode.SUN`, set `trackingBody` to the vessel's star and call
    `GetTrackingBodyTransforms()`.
  - Do it after `OnStart`, with a postfix, and again on each switch for loaded vessels.
  - Breaking Ground solar panels (`ModuleGroundSciencePart` with `isSolarPanel`) get their `trackingBody` and
    `trackingTransformScaled` set through reflection; the fields are protected. They have no distance term, so they
    give full power whenever the star is visible, as in stock.
- **Distance and luminosity come for free.** They arrive through `vessel.solarFlux`, which §3 now computes from the
  ProxyStar.
- **Deferred.** A separate part module is deferred to binary stars. When needed, add it at part-compile time, without
  ModuleManager.
- **No change to unloaded vessels.** Stock has no background EC for regular panels.

### 5. Home-system side effects of a shown ProxyStar
While a system is materialized, the ProxyStar orbits Kerbol at 1e13 m:
- `GetSolarExtents` stretches to about 1e13 m, so home contracts can ask for solar orbits that far out.
- Sentinel can target it.
- It can change which planet comets are generated around.

Exclude pool slots in those three places. Each needs a decompile check before patching.

## Steps (each tested in game through the bridge)
1. **Readouts.** Add to `pg /status`: active star, `FlightIntegrator.sunBody`, `PhysicsGlobals.SolarLuminosity`,
   `vessel.solarFlux`, and EC/s of the active vessel's panels.
   - Baseline today: home Kerbin orbit, and the pool planet orbit.
2. **Flux and heat** (§3).
   - Check: at the pool planet, `solarFlux` = L/(4πd²) for the ProxyStar, with d its orbit radius.
   - Check: at Kerbin, flux is unchanged (≈1360 W/m² at Kerbin's distance).
   - Check: no exceptions with atmospheres in either system.
3. **Panels** (§4).
   - Check: the stock probe (*Ion-Powered Space Probe*, with panels) charges at the expected EC/s at the pool planet and
     at Kerbin.
   - Check: it is zero in the planet's shadow.
4. **Lights** (§2).
   - Check by screenshot: the vessel and planet are lit from the ProxyStar's side.
   - Check: the flare is on the ProxyStar, Kerbol gives no light, and switching home restores stock exactly.
5. **Time of day and atmosphere glow** (§2 prefixes).
6. **Home side effects** (§5).
7. **Distance sweep.** D = 1e12, 1e13 and 1e14 m, on a new save for each (it changes `PoolLayout.Version`). Measure:
   - scaled-space jitter and orbit lines;
   - flux accuracy;
   - landing (wheels, legs, origin distance);
   - the return to KSC.

   Choose D from the numbers.
8. **Results.** Write `docs/m2-results.md` and update 00-SUMMARY C8 and research 06 where this plan corrects them.

## Open questions for the owner
- How bright and what colour generated stars should look. M2 maps temperature to colour and √L to flare brightness;
  the exact curves are a taste decision.
- Whether contracts should ever reach foreign systems. §5 only stops home contracts from leaking outward.
