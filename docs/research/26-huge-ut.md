# P4 research: what breaks at very large universal time (UT)

Written for P4 step 3 ("cruise and the time skip", `docs/p4-plan.md`) after the owner remembered hearing that KSP
crashes or breaks beyond about 10 million years of time warp. Sources: an ILSpy decompile of the Almost-Stock KSP
1.12.5 `Assembly-CSharp.dll` (`ilspycmd -p`, cited `acs/File.cs:line`, the same convention as research 24 and 25), the
repo at `p5-plan` 37c3a7b, and a web search (KSP forum, Reddit, the old bug tracker, GitHub). Read-only research,
2026-12-05. Nothing was run in game for this report.

## Summary

### The "10 million years" claim
- **No crash.** No report of KSP 1 crashing at a large UT was found. In stock code nothing checks UT against a limit,
  and nothing throws below about 2e16 s (§4.1). Saves keep UT exactly (§5).
- **The number has a real basis, though: the clock stops.** Stock advances the clock by adding 0.02 s × the warp rate
  to a double every physics tick (`acs/Planetarium.cs:323`). From UT 2^48 s = 2.81e14 s, 0.02 s is less than half the
  spacing between doubles. Each addition rounds back to the same value, so **at 1× the clock stops**: 8.9 million
  years on the Earth calendar, 30.6 million Kerbin years (§2).
- **Physics warp and rails warp keep it going longer.** Physics warp 2× and 3× until 5.6e14 s, 4× until 1.1e15 s;
  rails warp at 100,000× until 1.8e19 s.
- **Where the number came from.** Two forum posts estimated it from double precision and the physics time step; neither
  was a test. One in 2014 said "around 10^14 seconds, or a few million years"; one around 2018 said "12 million
  kerbin years, give or take" (§7).
- **Things go wrong well before the clock stops.** From 4.4e12 s (478,000 Kerbin years) the 1× clock runs 2.3 % slow;
  from 3.5e13 s it is off by 17 % to 56 % (§2).

### Findings
1. **The clock rounds every tick.** At 1× each tick adds a whole number of double spacings near 0.02 s:
   - **Up to about 3.4e10 s** (3,700 Kerbin years): the 1× rate is right to 2.3e-5.
   - **2.75e11 to 4.4e12 s:** +0.098 %. Our 1e12 s limit is in this range.
   - **Higher:** −2.3 % (from 4.4e12 s), then +17 %, −22 %, +56 %, then stopped (from 2.81e14 s).

   This is **Verified (code)**: `acs/Planetarium.cs:306-336` together with IEEE arithmetic (§2).
2. **Inferred (code):** while you fly at 1×, vessels on rails and planets follow the clock, but your own vessel
   follows physics at 0.02 s per tick. So a packed vessel near you drifts at its orbital speed × the clock's error:
   - about 2.2 m/s in low Kerbin orbit at UT 1e12 s;
   - 5 cm/s at 1e10 s;
   - 53 m/s at 5e12 s.

   It shows while a docking target is between 200 m and 2.25 km away (loaded but packed). UNVERIFIED in game (§3,
   test T2).
3. **Orbits and body rotation follow the clock to about one UT spacing** (`acs/Orbit.cs:1029`,
   `acs/CelestialBody.cs:1000`). The error does not build up over time:

   | UT | Kerbin on its orbit | Kerbin's equator (from rotation) |
   |---|---|---|
   | 1e10 s | 1.8 cm | 0.3 mm |
   | 1e12 s | 1.1 m | 2 cm |
   | 1e14 s | 145 m | 2.7 m |

   An orbit packed recently (a recent epoch) is exact at any UT (§4.2–4.3). P0.12 measured 5 cm after a 1e10 s skip.
4. **Dates.** Stock keeps only the year count in an `int`; days are counted inside the year (`acs/KSPUtil.cs:695-709`).
   - **The date display breaks at 2^31 years:** 1.98e16 s on the Kerbin calendar, 6.77e16 s on the Earth calendar.
     It shows a negative year, or `Mathf.Abs(int.MinValue)` throws an `OverflowException` every frame. Sources
     differ (§4.1, §7).
   - **A day count in an `int` (2^31 days, 4.6e13 s) appears in one stock place only:** KerbNet's anomaly roll, which
     is cosmetic (§4.4).
5. **Cosmetic only, at our UTs:**
   - The Sun's surface animation, Kerbol's shader and the KSC dishes cast UT to `float`, so they freeze or step.
   - The contract cancellation penalty casts dates to `float`; that is accurate enough below about 1e13 s.

   See §4.4–4.5.
6. **Not limits:**
   - `Planetarium.SetUniversalTime`: a plain assignment, with no check.
   - Saves: written with `G17`, so they round-trip exactly.
   - Alarms and contract deadlines: doubles.
   - Patched-conic solvers: their loops are bounded.
   - Hyperbolic orbits: they converge at any mean anomaly.
   - Krakensbane and `OrbitPhysicsManager`: they do not read UT.

   See §5.
7. **Mods (read in source, not tested):**
   - **Kerbal Alarm Clock** computes minutes and seconds from `(Int32)UT`, so its date display goes wrong past 2^31 s
     = 2.1e9 s (233 Kerbin years). Ordinary cruises reach that date.
   - **RSSTimeFormatter** throws past about 2.5e11 s.
   - **Kronometer** overflows at 2^31 days.

   See §6.

### Recommendation
- **Keep the hard cap on arrival UT at 1e12 s** (`TravelSettings.KspUniversalTimeLimitS`). Nothing in stock breaks
  below it. The margins:
  - 4.4× to the step where the 1× clock error jumps from 0.1 % to 2.3 % (4.4e12 s);
  - 281× to the 1× clock stop (2.81e14 s);
  - about 20,000× to the date overflow (1.98e16 s).
- **The trip-duration cap is a gameplay choice, not a precision limit.** The skip is one assignment, and it was exact
  up to +1e10 s in game (P0.12). Keep O8's 1e10 s (1,087 Kerbin years): it is the largest skip measured, and 100 such
  trips fit under the UT cap.
- **Run test T2 (drift) at 1e11 and 1e12 s.**
  - If a packed target drifts about 2 m/s at 1e12 s as predicted, lower the default `MaxUniversalTimeS` to 1e11 s.
    There the error is 0.021 % (0.5 m/s in low Kerbin orbit), which still allows about 475 ly of cruising at 0.15 c.
    Also show the warning in §8.3 above 1e11 s.
  - If no drift is seen, keep 1e12 s and no warning.
- **No Harmony patch is needed** for UTs up to 1e12 s. A compensated clock (§8.4) would remove the rate error.
  Consider it only if T2 shows a problem, or if the owner wants caps above 1e12 s.
- **Small follow-ups:**
  - Research 09 §7's "1e15 s" line should be read as superseded by §2 here.
  - The `KspUniversalTimeLimitS` comment can cite this report.
  - `TravelFormat.Date` always uses the Kerbin calendar, but stock follows the Earth-calendar setting (§8.5).

## Sources and method

- **Stock code.** `acs/File.cs:N` is line N of the `ilspycmd -p` output of the Almost-Stock 1.12.5
  `Assembly-CSharp.dll` (not in the repo). `Planetarium.cs:542-560` matches the P4 plan's citation. Namespaced types sit
  in folders (`KSP.UI/UIPlanetariumDateTime.cs`, `Contracts/Contract.cs`). Decompiler noise (`switch (5) { case 0:
  continue; }`, `if (1 == 0)`) is ignored.
- **Search.**
  - Every cast of a UT expression to `float`, `int` or `long` was searched for, including locals assigned from UT.
  - Every `for (double …)` loop and every non-trivial `while` loop was searched for in `Orbit`, `PatchedConics`,
    `PatchedConicSolver`, `TimeWarp`, `OrbitDriver`, `OrbitPhysicsManager` and the alarm clock.
  - Large constants were searched for in all 130 files that read UT.
  - Then the classes the brief named were read.
- **Numbers.** Double spacing is ulp(x) = 2^(⌊log₂x⌋−52). The clock rates were checked by repeated addition in Python
  (IEEE doubles, round to nearest even), not just by formula.
- **Web.** The forum (Cloudflare challenge), the old bug tracker (gone) and the KSP wiki could not be read directly, so
  those entries come from search-engine snippets and are marked so. GitHub sources were read in full.
- **Labels.**
  - **Verified (code):** read in the decompile, our source or a mod's source.
  - **Inferred (code):** follows from the code, not seen in game.
  - **Web (first-hand):** a player's own report.
  - **Web (estimate):** reasoning, not a test.
  - **UNVERIFIED:** none of these; each has a test in §9.

## 1. How KSP keeps time

- **The clock is one double, `Planetarium.fetch.time`** (`acs/Planetarium.cs:62`).
  - Every `FixedUpdate`, unless paused, it does `time += fixedDeltaTime * timeScale` (`:323`). Then it updates every
    body from the root (`:335-336`).
  - `fixedDeltaTime` is a double field, 0.02 (`:82`), and nothing else assigns it.
  - `timeScale` is the warp rate (`acs/TimeWarp.cs:1110-1112`).
- **Physics steps the other way.** In physics warp, `Time.timeScale` is the rate and `Time.fixedDeltaTime` is
  0.02 f × rate (`acs/TimeWarp.cs:1113-1136`). In rails warp both stay at 1 and 0.02 f. Either way, one tick advances
  UT by 0.02 × rate.
- **`SetUniversalTime(t)` is `fetch.time = t`** (`acs/Planetarium.cs:542-560`). It does no range check, and stock
  has no other UT limit. The only large constant in any UT-reading file is `PatchedConicSolver.outerReaches = 1E+20`, a
  distance (`acs/PatchedConicSolver.cs:38`).
- **Everything on rails is a function of the clock.**
  - Bodies: `CelestialBody.CBUpdate` rotates each body from UT (`acs/CelestialBody.cs:1000`), then
    `orbitDriver.UpdateOrbit()` places it (`:1037`).
  - Packed vessels: `OrbitDriver.updateFromParameters` calls `orbit.UpdateFromUT(UT)` (`acs/OrbitDriver.cs:607-614`).
- **Vessels in physics are not.**
  - An unpacked vessel moves by PhysX. Its orbit is rebuilt from its state every tick:
    `TrackRigidbody(…, -fdtLast)` → `orbit.UpdateFromStateVectors(pos, vel, refBody, UT − fdt)`
    (`acs/OrbitDriver.cs:262-329`, `484-597`).
  - Its dominant body stays put in world space: its `reverse` driver moves the parent instead (research 25 §1.1).
- **Saved state.**
  - `FLIGHTSTATE/UT` is written with `AddValue(string, double)` → `ToString("G17", InvariantCulture)`
    (`acs/FlightState.cs:439`, `acs/ConfigNode.cs:2928-2938`), so it round-trips exactly.
  - Orbits (`EPH`, `MNA`) and maneuver nodes are written the same way (`acs/OrbitSnapshot.cs:357-358`,
    `acs/ProtoVessel.cs:3310-3311`, `acs/ManeuverNode.cs:279`).

## 2. The clock at large UT

Adding 0.02 to a double t gives the nearest representable number to t + 0.02. When the spacing ulp(t) is not much
smaller than 0.02, the step comes out as round(0.02 / ulp) × ulp. So the 1× clock runs at the wrong rate, and it
stops once 0.02 < ulp/2, i.e. ulp ≥ 0.0625 s, from t = 2^48 s. **Verified (code)** for the rule; the rates below were
checked by repeated addition.

| UT (s) | Kerbin years | Earth years | Spacing (s) | Step at 1× (s) | 1× clock rate |
|---|---|---|---|---|---|
| below 8.6e9 (2^33) | below 934 | below 272 | ≤ 9.5e-7 | 0.02 | within 2.3e-5 |
| 8.6e9–3.4e10 | 934–3,730 | 272–1,090 | 1.9e-6–3.8e-6 | 0.0200005 | +2.3e-5 |
| 3.4e10–6.9e10 | 3,730–7,470 | 1,090–2,180 | 7.6e-6 | 0.0199966 | −1.7e-4 |
| 6.9e10–1.37e11 | 7,470–14,900 | 2,180–4,360 | 1.5e-5 | 0.0200043 | +2.1e-4 |
| 1.37e11–2.75e11 | 14,900–29,900 | 4,360–8,720 | 3.1e-5 | 0.0199890 | −5.5e-4 |
| **2.75e11–4.4e12** (our cap 1e12) | 29,900–478,000 | 8,720–139,000 | 6.1e-5–4.9e-4 | 0.0200195 | **+9.8e-4** |
| 4.4e12–3.5e13 (2^42–2^45) | 478,000–3.8 M | 139,000–1.1 M | 9.8e-4–3.9e-3 | 0.01953 | −2.3 % |
| 3.5e13–7.0e13 | 3.8 M–7.6 M | 1.1 M–2.2 M | 7.8e-3 | 0.0234 | +17 % |
| 7.0e13–1.4e14 | 7.6 M–15.3 M | 2.2 M–4.5 M | 0.0156 | 0.0156 | −22 % |
| 1.4e14–2.8e14 | 15.3 M–30.6 M | 4.5 M–8.9 M | 0.0313 | 0.0313 | +56 % |
| **from 2.81e14 (2^48)** | **30.6 M** | **8.9 M** | ≥ 0.0625 | **0** | **stopped** |

Each warp rate stops at its own UT, from that point on. Stock's warp rates are set in the `TimeWarp` prefab, not in
code (`acs/TimeWarp.cs:35-39`); the ones listed are the stock defaults.

| Warp | UT per tick | Clock stops from |
|---|---|---|
| 1× | 0.02 s | 2^48 = 2.8e14 s |
| 2×, 3× (physics) | 0.04, 0.06 s | 2^49 = 5.6e14 s |
| 4× (physics), 5× (rails) | 0.08, 0.1 s | 2^50 = 1.1e15 s |
| 10× | 0.2 s | 2^51 = 2.3e15 s |
| 50× | 1 s | 2^53 = 9.0e15 s |
| 100× | 2 s | 2^54 = 1.8e16 s |
| 1,000× | 20 s | 2^58 = 2.9e17 s |
| 10,000× | 200 s | 2^61 = 2.3e18 s |
| 100,000× | 2,000 s | 2^64 = 1.8e19 s |

Physics warp has its own rate errors below these points; at 1e12 s, 4× runs at 0.99945.

**What a stopped or wrong clock touches (Inferred (code)):**
- **Everything that reads UT** runs at the clock's rate, or stands still:
  - planets and their rotation, the sun's direction, and packed vessels;
  - maneuver-node countdowns, the date and MET (`acs/Vessel.cs:7753`);
  - alarms;
  - resource converters, which use the UT difference (`acs/BaseConverter.cs:451`).
- **Everything that uses the physics step does not:** engines, fuel flow and an unpacked vessel's motion.
- **The 2013 symptoms match this picture.** A UT corrupted to a huge value by a locale bug gave "time to maneuver
  node only decreases in warp time" (§7, rows 5–6).

## 3. Drift between the vessel you fly and vessels on rails

**Inferred (code); UNVERIFIED in game (T2).**

- **Two vessels follow two different clocks.** At 1× your vessel is unpacked: physics moves it 0.02 s per tick
  relative to its dominant body, which stays fixed in world space. A packed vessel in the same sphere of influence is
  placed from its orbit at UT every tick (§1). So when the clock's step is 0.02 × (1 + ε), the packed vessel advances
  ε × its orbital speed faster than yours.
- **Krakensbane does not change this.** It shifts the whole world by the same physics step.
- **Where it shows.** Stock packs vessels in orbit outside 350 m and unpacks them inside 200 m, and loads them inside
  2.25 km (`acs/VesselRanges.cs:140`). So it shows during a docking approach between 200 m and 2.25 km.
- **The readouts hide it.** The target's relative-velocity readout uses its orbital velocity, so it shows the true
  relative speed while the target slides. At unpack there is no jump: physics takes over from wherever the target is.

| UT | ε (1×) | Low Kerbin orbit (2.28 km/s) | Kerbin-like star orbit (9.3 km/s) |
|---|---|---|---|
| 1e9 s (stock, 109 years) | −9.5e-7 | 2 mm/s | 9 mm/s |
| 1e10 s | +2.3e-5 | 5 cm/s | 21 cm/s |
| 1e11 s | +2.1e-4 | 0.49 m/s | 2.0 m/s |
| 2e11 s | −5.5e-4 | 1.3 m/s | 5.1 m/s |
| 1e12 s | +9.8e-4 | 2.2 m/s | 9.1 m/s |
| 5e12 s | −2.3e-2 | 53 m/s | 218 m/s |
| 1e14 s | −0.22 | 500 m/s | 2,000 m/s |

**A small jump when a vessel goes on rails.** A vessel in physics is given an orbit epoch one physics step back
(`acs/OrbitDriver.cs:548`, `fdtLast`). When it goes on rails it is propagated with the clock's step instead of 0.02 s,
so it jumps by speed × (step − 0.02): 4.5 cm in low Kerbin orbit at 1e12 s, 1.1 m at 5e12 s.

**What does not drift:**
- Landed vessels: they are placed from latitude and longitude on the same body.
- A vessel in atmosphere: its rotating frame is self-consistent; only the sky turns at the clock's rate.
- Anything when every vessel is packed, as in the trip's skip (P0.12).

## 4. Precision of orbits, rotation, dates and other casts

### 4.1 Dates (`acs/KSPUtil.cs`)

- **The year lengths are stock values.** `DefaultDateTimeFormatter` uses Kerbin day 21,600 s and year 9,201,600 s,
  and Earth day 86,400 s and year 31,536,000 s (`:141-147`). The calendar follows `GameSettings.KERBIN_TIME`
  (`:672-690`). This confirms the value research 09 §7 left UNVERIFIED.
- **Every print goes through `get_date_from_UT`** (`:695-709`): `PrintDate`, `PrintDateCompact`, `PrintDateDelta`,
  `PrintTime`, `PrintTimeLong` and `PrintTimeStamp` (`:226-1790`). The function:
  - `int years = (int)(time / year_len)`;
  - subtracts the whole years, then works in `int` seconds inside the year, which always fit;
  - stores `Mathf.Abs` of each part in `absDateHolder`.
- **Only the year count can overflow.** That happens at 2^31 years: 1.976e16 s on the Kerbin calendar, 6.77e16 s on
  the Earth calendar. Beyond it the conversion of an out-of-range double to `int` is undefined in C#.
  - LunaMultiplayer's fix says Mono gives `int.MinValue`, and `Mathf.Abs(int.MinValue)` then throws
    `OverflowException`. The stock clock widget calls `PrintDate` every frame (`acs/KSP.UI/UIPlanetariumDateTime.cs:68`),
    so the log fills with exceptions (§7 row 4).
  - A forum post around 2018 says the time "becomes negative" one second past that point (§7 row 1).
  - Either way it is far beyond us. Which one happens depends on how Mono converts, which is UNVERIFIED (T3).
- **The brief's 2^31-day overflow (4.6e13 s) does not apply to the stock date.** Days are taken inside the year. It
  applies to KerbNet (§4.4) and to Kronometer (§6).

### 4.2 Orbits (`acs/Orbit.cs`)

- **Elliptic orbits:** `getObtAtUT` is `(UT − epoch + ObTAtEpoch) % period` (`:1029`). The `%` on doubles is exact,
  so the error is the rounding of `UT − epoch` and of the sum: about one ulp of the result.
  - A recent epoch (a vessel packed recently) makes `UT − epoch` exact.
  - An old epoch (bodies, vessels parked for a long time) gives a time error of about ulp(UT), i.e. a position error
    of speed × ulp(UT).
  - `getMeanAnomalyAtUT` (`:1855`) behaves the same.
- **Hyperbolic orbits:** `ObT = ObTAtEpoch + (UT − epoch)`, not wrapped (`:1058`). `solveEccentricAnomalyHyp` starts
  from asinh(2M/e) and runs Newton steps (`:1702-1736`). H ≈ ln(2M/e) stays below 710 (where `sinh` overflows) for
  any finite M, so it converges for any UT.
- **NaN:** `solveEccentricAnomalyStd` exits its loop on NaN (`:1634`).
- **No accumulation.** Every call recomputes from UT, so errors do not build up; they are bounded by the UT spacing.

### 4.3 Body rotation (`acs/CelestialBody.cs:1000`, `acs/Planetarium.cs:212`)

- **The formula:** `rotationAngle = (initialRotation + 360 × rotPeriodRecip × UT) % 360`.
- **The error has two parts of the same size:**
  - the clock's spacing: 360 × ulp(UT) / P degrees;
  - the rounding of the product: ulp(360 × UT / P) degrees.
- **It is the same for all code at a given UT**, so landed vessels and the terrain agree. It only shows as stepping of
  the sky, or of the terrain seen from above the inverse-rotation altitude.

| UT | Spacing | Kerbin on its orbit (9.28 km/s) | Old-epoch orbit in LKO (2.28 km/s) | Kerbin rotation (P = 21,549 s) | Kerbin's equator (175 m/s) |
|---|---|---|---|---|---|
| 1e10 s | 1.9e-6 s | 1.8 cm | 4 mm | 3.2e-8° | 0.3 mm |
| 1e12 s | 1.2e-4 s | 1.1 m | 0.28 m | 2.0e-6° | 2 cm |
| 1e14 s | 0.0156 s | 145 m | 36 m | 2.6e-4° | 2.7 m |
| 2.81e14 s | 0.0625 s | 580 m | 142 m | 1.0e-3° | 11 m |

A generated planet with a fast spin scales with its equatorial speed. For example, 1,000 m/s gives 12 cm at 1e12 s.

### 4.4 Integer casts outside the date

| Where | What | Fails at | Effect |
|---|---|---|---|
| `acs/KSP.UI.Dialogs/KerbNetDialog.cs:3002` | `(int)Math.Floor((UT + r) / day)` picks which anomalies KerbNet shows each day | 2^31 days: 4.64e13 s Kerbin (5.0 M years), 1.86e14 s Earth | No exception (unchecked); the daily roll stops changing. Cosmetic. |
| `acs/DishController.cs:114, 142, 237` | KSC dish animation: `(float)UT`, `Mathf.FloorToInt(time / 100)` seeds `Random.InitState` | Steps get coarse from about 1e9 s; the int overflows at 2.1e11 s | Dishes jump, then stop. Cosmetic. |
| `acs/Expansions.Missions.Editor/GAPCelestialBody.cs:949-956` | Mission editor light-cycle label, `int` years × `int` year length | 234 Kerbin / 69 Earth years | Wrong label in the Making History mission editor only. |

### 4.5 Float casts

| Where | What | At our UTs |
|---|---|---|
| `acs/SunShaderController.cs:202` | `(float)UT × speedFactor` drives the Sun's surface texture offsets | The float spacing is 2 s from 1.7e7 s, 1,024 s at 1e10 s and 65,536 s at 1e12 s, so the animation is frozen. Cosmetic; already choppy in long stock games. |
| `acs/TrackingStationDishMovement.cs:63` | `(float)(UT × rotSpd)` as an angle | Steps or freezes. Cosmetic. |
| `acs/Contracts/Contract.cs:1240` | Cancellation penalty: `InverseLerp((float)accepted, (float)deadline, (float)finished)` | 65,536 s steps at 1e12 s, which is 0.4 % of a 2-year deadline. At 1e14 s the steps are 0.9 Kerbin year, so the penalty fraction is wrong. |
| `acs/GasGiantMaterialControls.cs:288-290` | Takes `UT % divisor` in double first | Fine. |
| `acs/ModuleDeployableSolarPanel.cs:791`, `acs/Expansions.Serenity.DeployedScience.Runtime/DeployedScienceExperiment.cs:972` | Cast UT differences, not UT | Fine. |

Our own code was checked the same way:
- `CloudLayerScaled` takes the fraction in double before casting (`src/ProceduralGalaxies/Pool/CloudLayerScaled.cs:140-141`).
- `TravelFormat` uses `long` (`src/ProceduralGalaxies.Core/Travel/TravelFormat.cs:25-57`), which is fine to 9.2e18 s.

## 5. Checked and not a limit

- **`Planetarium.SetUniversalTime`:** an assignment with no check (`acs/Planetarium.cs:542-560`). The skip itself is
  exact at any value; P0.12 measured exact skips up to +1e10 s with every vessel packed.
- **Saves:** UT, orbit epochs and mean anomalies, and maneuver-node UTs are written with `G17` (§1).
  - The one exception: the contract `values` string concatenates doubles with the default `ToString()`
    (`acs/Contracts/Contract.cs:3835`), which keeps 15 significant digits. That rounds deadlines by at most 0.5 s at
    1e14 s. Harmless.
- **Alarms:**
  - `AlarmTypeBase.ut` is a double, and `TimeToAlarm = ut − currentUT` (`acs/AlarmTypeBase.cs:15, 83, 283`).
  - An alarm triggers at `TimeToAlarm <= 0` (`acs/AlarmClockScenario.cs:524`).
  - A skip fires every alarm in the window; that is already in the P4 plan.
- **Contracts:** `dateDeadline` and `dateExpire` are doubles, compared as `GameTime >= dateDeadline`
  (`acs/Contracts/Contract.cs:132-138, 2820, 2894`).
- **Patched conics:**
  - The SOI bisection halves `dT` until it is below `epsilon` = 1e-4 s, so it always ends (`acs/Orbit.cs:3415-3539`,
    `acs/PatchedConics.cs:26`). Above 1.1e12 s, where ulp(UT) > 2e-4 s, its last refinements do nothing.
  - The closest-approach solver is bounded by `maxIterations` (`acs/Orbit.cs:3216`).
  - No stock loop steps a UT by a fixed amount: the only `for (double …)` loops step anomalies, for orbit drawing
    (`acs/Orbit.cs:2379, 2413`).
- **No UT reads:** Krakensbane, `FloatingOrigin` and `OrbitPhysicsManager` do not read UT. `FlightIntegrator` reads it
  once (`acs/FlightIntegrator.cs:2214`).
- **Asteroids and comets:** spawn lifetimes are relative (`acs/ScenarioDiscoverableObjects.cs:639-727`).

## 6. Mods

All read in source on GitHub; none tested.

- **Kerbal Alarm Clock** (TriggerAu, `KerbalAlarmClock/FrameworkExt/KSPTimeSpan.cs`):
  - `Minutes => (Int32)UT / 60 % 60` and `Seconds => (Int32)UT % 60` (lines 67, 75).
  - So its minutes and seconds go wrong past 2^31 s = 2.15e9 s (233 Kerbin years, 68 Earth years). Years and days use
    a double division and are fine.
  - Its Earth-calendar mode uses `DateTime.AddSeconds`, which throws past year 9999.
  - Our cruises pass 2.15e9 s after a few trips (85.8 years per 3.75 ly at 0.15 c). Expect wrong minutes and seconds
    in KAC's date display. UNVERIFIED in game (T3).
- **RSSTimeFormatter** (KSP-RO): `new DateTime(1951, 1, 1).AddSeconds(UT)`, which throws past year 9999, about
  2.5e11 s. This is only for Real Solar System players.
- **Kronometer:** day and year counts are cast to `int` (`(int)(time / year)`, `(int)(left / day)`). They overflow at
  2^31 years or days of the configured calendar, i.e. 2^31 days = 4.6e13 s with 6-hour days.
- **LunaMultiplayer** (`LmpClient/Harmony/DefaultDateTimeFormatter_ClampDateInputs.cs`, read in full):
  - It clamps the UT given to the stock formatter to 1e15 s, because servers saw subspace times near 7.5e18 s.
  - It describes the `int.MinValue` / `OverflowException` path of §4.1.
  - It calls 1e15 s "far above any realistic in-game UT (~32 million Earth years)".
- **Principia:** its `Instant` is a double of seconds. No issue about far-future time was found.
- **EVE Redux and Scatterer:** not checked for large-UT handling (outside stock); T5 looks at them.

## 7. Web reports

| # | Source | KSP | UT / year | What | Credibility |
|---|---|---|---|---|---|
| 1 | Forum topic 179117, "Does KSP have a time limit" | 1.x (about 2018, from the topic number) | 2^31 Kerbin years (UT 1.976e16 s); 1e14 s | One poster: "the time becomes negative" one second past year 2,147,483,647 + 425 d 5:59:59. Another: "on-rails stuff will break" above 1e14 s, "12 million kerbin years, give or take. Could happen 10x or 100x earlier". A third: time "stops completely" (context unclear). | Snippet only. The first is specific but may be computed; the second is an estimate. |
| 2 | Forum topic 74734, "Max number of year" | 0.23.5 (2014) | 58 or 233 years; 1e14 s | Asks whether the limit is 58 or 233 years (2^31 s over a 24-hour or 6-hour year). One reply: past year 233 "the display shows -233 years ... and freezes, and orbits continue as expected IIRC". Another: precision "issues will start to arise around 10^14 seconds, or a few million years". | Snippet only. A recollection of pre-1.0 display behaviour, plus an estimate. |
| 3 | Reddit r/KerbalSpaceProgram, "Weekly challenge: Voyager" (June 2012), comment c57mhog | 0.15/0.16 | 68 years | A "68-year limit" from 32-bit seconds, disputed as a display bug. | Snippet only; very old. |
| 4 | LunaMultiplayer, `DefaultDateTimeFormatter_ClampDateInputs.cs` (PR #709, merged 2026-07-20) | 1.12 | 1.97e16 s (Kerbin), 6.77e16 s (Earth); servers saw 7.5e18 s | `get_date_from_UT` casts to `int`; on Mono out-of-range gives `int.MinValue`; `Mathf.Abs` throws `OverflowException`; `UIPlanetariumDateTime.Update` throws every frame. Fix: clamp to 1e15 s. | Read in full; it agrees with the decompile (§4.1). Exceptions and log spam, not a crash. |
| 5 | Old bug tracker #1843 "Maneuver Node moves on handle-click", linked #800 "Time to maneuver node only decreases in warp time" (2013) | about 0.22, Ubuntu | "extremely high"; not given | A UT saved without its decimal separator (locale bug) loaded as a huge value. The node jumps when clicked; the time to the node does not go down at 1×, only under warp. Fixed by setting UT to 1. | Snippet only; first-hand. It matches a stopped 1× clock (§2). |
| 6 | Forum topic 53930, "problem with the physicengine - time is not calculated correct" | 0.22, Linux | about 150 million years | Same locale bug. Times are calculated wrongly for the flown ship, and maneuver times disagree. Fixed by resetting UT, MET and launch time. | Snippet only; first-hand. |
| 7 | KSP Community Fixes README and issues | 1.12 | none | No patch or issue about large UT, date overflow or UT precision. Its time patches are `FixGetUnivseralTime` (editor), `TimeWarpOrbitShift` (CPU load) and `StockAlarmCustomFormatterDate` (Kronometer calendars). | Read. A negative result. |
| 8 | Issue searches: Kerbal Alarm Clock, Kronometer, RSSTimeFormatter, HyperEdit, Kopernicus, RSS, TimeControl, Principia; Steam discussions; YouTube; Reddit | any | none | No report of planets jittering, rotation breaking or saves corrupting at large UT. | A negative result. |

KSP 2 has its own report (orbits stop changing under thrust warp after about 1.35e8 s; KSP 2 forum topic 218592).
It is a different engine and is not relevant here.

**Verdict.** The "10 million years" figure traces to estimates in rows 1–2, not to a test. On the Earth calendar it
matches where the 1× clock stops (8.9 million years; §2). "Crashes" has no support anywhere. The only stock fault with
evidence is the date formatter at about 2.1 billion years, which fills the log with exceptions or shows a negative
year.

## 8. What it means for travel

### 8.1 The cap on arrival UT
- **The limits, lowest first.**
  - 1e10 s (where P0.12 measured): the 1× clock is right to 2.3e-5.
  - 4.4e12 s: the first large step, a −2.3 % clock (§2–3).
  - 4.64e13 s: KerbNet's day roll (cosmetic).
  - 2.81e14 s: the 1× clock stops.
  - 1.98e16 s: the date display fails.
- **`KspUniversalTimeLimitS` = 1e12 s is supported by the evidence as a hard cap.**
  - The margins are 4.4×, 281× and about 20,000× to the last three.
  - The 1× clock error at the cap is +0.098 %, the same as anywhere from 2.75e11 to 4.4e12 s.
  - Nothing throws or corrupts below it.
- **The default `MaxUniversalTimeS` depends on T2.**
  - If T2 confirms the predicted 2 m/s drift at 1e12 s, set it to 1e11 s. The error there is +2.1e-4 (0.5 m/s in low
    Kerbin orbit), and it allows about 475 ly of cruising at 0.15 c (22.9 Kerbin years per ly).
  - Otherwise keep 1e12 s.
- **Do not allow values above 1e12 s** without the compensated clock (§8.4).
- **Jumps are not affected.** They add one KSP day, so they stay possible until the cap is within a day.

### 8.2 The cap on cruise duration
- **Precision does not need one.** The skip is one exact assignment, and what matters afterwards is the UT reached.
- **Keep O8's 1e10 s** (1,087 Kerbin years) as a gameplay limit:
  - it is the largest skip measured in game (P0.12);
  - 100 such trips fit under a 1e12 s cap, and 10 under a 1e11 s cap.
- **Vessels left behind are fine after long skips.**
  - Parked vessels restored after a long skip are placed with a time error of about ulp(UT): under 0.2 m at 1e12 s
    in low Kerbin orbit.
  - Hyperbolic leftovers converge at any mean anomaly (§4.2).

### 8.3 Text for the confirm window
- **At the cap** (a blocking issue; the current text is `TripPlanner.cs:226-228`): "Arrival would be in Year 108,679,
  past the latest date this galaxy allows (Year 108,677). A jump takes about one day." Here 1e12 s is Year 108,677 on
  the Kerbin calendar.
- **Above the warning threshold** (1e11 s, only if T2 shows the drift): "Arrival is after Year 10,868. At dates this
  late KSP's clock is less precise: a vessel you approach can drift a few metres per second until it is within 200 m."
- **No warning is needed** for the date display, saves or orbits below the cap.

### 8.4 Stock fixes
- **None is needed up to 1e12 s.**
- **A compensated clock would remove the rate error.** It would be a Harmony patch on `Planetarium.FixedUpdate` that
  keeps the rounding residual and adds it back on the next tick, so the average step is exactly 0.02 × rate below
  2^48 s:
  - A tick's step could still be off by up to half a spacing (6e-5 s at 1e12 s, 14 cm in low Kerbin orbit), but that
    no longer builds up into drift.
  - The patch must reset its residual whenever anything else writes `Planetarium.fetch.time`: `SetUniversalTime`,
    `TimeWarp`'s overshoot correction at `acs/TimeWarp.cs:2430`, our skip, and mods such as Principia, TimeControl
    and LunaMultiplayer.
  - Worth it only if T2 shows the drift matters, or to allow caps above 1e12 s.
- **The date-formatter overflow is unreachable under our cap.** No patch.

### 8.5 Side finding
`TravelFormat.Date` and `TravelSettings.KspYearS` always use the Kerbin calendar. Stock shows Earth dates when
`GameSettings.KERBIN_TIME` is off (`acs/KSPUtil.cs:672-690`), so the confirm window and the stock clock would disagree
for those players.

## 9. In-game checks (for the lead)

All of these run in a throwaway copy of `pgtravel` through the bridge. Discard the save afterwards.

- **T1. Clock step (decides §2).**
  - In flight at 1×, set UT to 1e10, 1e11, 2e11, 1e12, 5e12, 5e13, 1e14, 2e14 and 3e14 s.
  - At each, log `Planetarium.GetUniversalTime()` over 250 `FixedUpdate`s and compute the mean step.
  - Expected: 0.0200005, 0.0200043, 0.0199890, 0.0200195, 0.01953, 0.0234, 0.015625, 0.03125 and 0 s.
  - At 3e14 s also try 2× physics warp (expected step 0.0625 s) and 5× rails warp (expected 0.125 s).
  - A cheap addition to the probe kit: a `GET clock-step {ticks}` route.
  - **Result (2026-12-05, Almost-Stock, `pgtravel`, discarded; route `GET /travel/probe/clock`, 300 ticks each):**
    every step exactly as predicted: 0.0200005, 0.0200043, 0.0199890, 0.0200195, 0.0195313, 0.0234375, 0.015625,
    0.03125 and 0 s (the clock stands still at 1× at 3e14 s). There, rails warp still moves it: 5× 0.125 s, 10× 0.1875 s
    per tick. §2 is confirmed; T2's drift follows from it but is not measured yet.
- **T2. Drift (decides §3 and the default cap).**
  - Two vessels in the same low Kerbin orbit, about 1 km apart; the target loaded but packed (200 m–2.25 km).
  - At UT 1e6, 1e11, 1e12 and 5e12 s, fly the active one at 1× for 60 s with no input and log the distance.
  - Expected change against the 1e6 baseline: about 0, 0.5, 2.2 and 53 m/s along the orbit.
- **T3. Display, alarms, saves.**
  - At UT 1e12, 3e14 and 2e16 s (past 1.976e16): the date at the top left, the stock alarm clock window, KAC if
    installed, then F5/F9.
  - Check `KSP.log` for exceptions.
  - Expected: correct dates at 1e12 and 3e14 s (the clock frozen at 1× at 3e14 s); a negative year or an
    `OverflowException` every frame at 2e16 s; KAC's minutes and seconds wrong past 2.15e9 s.
- **T4. P0.2 as planned, extended.**
  - The Tracking Station skip to 1e11 and 9.9e11 s, then into flight.
  - Check a landed vessel stays put through unpack, an orbiting vessel is where its orbit says, and no exceptions.
  - Add T1's step log to the flight part.
- **T5. Cosmetics (optional).**
  - At 1e12 s: Kerbol's surface animation and the KSC dishes (both expected frozen), and EVE clouds and Scatterer on
    the looks installs.
  - At 5e13 s: KerbNet's anomaly list (expected: no exception).

## Sources

**Our repo** (`p5-plan` 37c3a7b):
- Plans: `docs/p4-plan.md` (D6, Step 0 P0.2 and P0.12, step 3, O8).
- Research: `docs/research/09-interstellar-handoff.md` §7, `25-inflight-travel.md` §1.1, §3.2.
- Code:
  - `src/ProceduralGalaxies.Core/Travel/TravelSettings.cs`, `TripPlanner.cs` (222-228, 265), `TravelFormat.cs`;
  - `src/ProceduralGalaxies/Swap/TravelTransaction.cs` (`Skip`, 385-397);
  - `src/ProceduralGalaxies/Pool/CloudLayerScaled.cs`, `BodyReskinner.cs`;
  - `src/ProceduralGalaxies/Dev/TravelProbe.cs` (skip-check budget).

**KSP 1.12.5 decompile** (`acs/`):
- Clock, bodies and orbits:
  - `Planetarium.cs` (62, 82, 212, 306-336, 542-560);
  - `TimeWarp.cs` (35-39, 1110-1136, 2430);
  - `CelestialBody.cs` (997-1022, 1037);
  - `Orbit.cs` (1029, 1058, 1595-1736, 1855, 2379, 2413, 3216, 3415-3539);
  - `OrbitDriver.cs` (53, 262-349, 484-614);
  - `PatchedConics.cs` (26), `PatchedConicSolver.cs` (38);
  - `VesselRanges.cs` (130-142); `Vessel.cs` (7753); `FlightIntegrator.cs` (2214).
- Dates and saves:
  - `KSPUtil.cs` (141-147, 178-215, 226-470, 672-709, 721-1790);
  - `KSP.UI/UIPlanetariumDateTime.cs` (68);
  - `ConfigNode.cs` (2928-2938); `FlightState.cs` (439); `OrbitSnapshot.cs` (357-358); `ProtoVessel.cs` (3310-3311);
    `ManeuverNode.cs` (279).
- Alarms and contracts: `AlarmTypeBase.cs` (15, 83, 283); `AlarmClockScenario.cs` (520-562);
  `Contracts/Contract.cs` (132-153, 1240, 2650-2700, 2820, 2894, 3835).
- Casts:
  - `KSP.UI.Dialogs/KerbNetDialog.cs` (2994-3004); `DishController.cs` (99-246);
    `TrackingStationDishMovement.cs` (63); `SunShaderController.cs` (202-212);
  - `GasGiantMaterialControls.cs` (288-290); `Expansions.Missions.Editor/GAPCelestialBody.cs` (947-971);
  - `ModuleDeployableSolarPanel.cs` (791); `Expansions.Serenity.DeployedScience.Runtime/DeployedScienceExperiment.cs`
    (972).
- Other: `BaseConverter.cs` (416-453); `ScenarioDiscoverableObjects.cs` (639-727).

**Web:**
- KSP forum (Cloudflare; search snippets only):
  - https://forum.kerbalspaceprogram.com/topic/179117-does-ksp-have-a-time-limit
  - https://forum.kerbalspaceprogram.com/topic/74734-max-number-of-year
  - https://forum.kerbalspaceprogram.com/topic/53930 (0.22 locale bug)
  - https://forum.kerbalspaceprogram.com/topic/218592 (KSP 2, contrast only)
- Old KSP bug tracker issues #1843 and #800 (bugs.kerbalspaceprogram.com no longer resolves; search snippets only).
- Reddit r/KerbalSpaceProgram, "Weekly challenge: Voyager", June 2012, comment c57mhog (search snippet only).
- LunaMultiplayer:
  https://github.com/LunaMultiplayer/LunaMultiplayer/blob/master/LmpClient/Harmony/DefaultDateTimeFormatter_ClampDateInputs.cs
  (read in full).
- KSP Community Fixes: https://github.com/KSPModdingLibs/KSPCommunityFixes (README and issue search).
- Kerbal Alarm Clock: https://github.com/TriggerAu/KerbalAlarmClock (`KerbalAlarmClock/FrameworkExt/KSPTimeSpan.cs`,
  `KSPDateTime.cs`).
- RSSTimeFormatter: https://github.com/KSP-RO/RSSTimeFormatter
- Kronometer: https://github.com/Kopernicus/Kronometer
- Principia: https://github.com/mockingbirdnest/Principia (`geometry/instant.hpp`; issue search).
- Unity `Mathf.Abs(int)` calls `System.Math.Abs(int)`, which throws `OverflowException` for `int.MinValue`. This is
  standard .NET behaviour, and the LunaMultiplayer source above relies on it. The Unity source was not re-fetched for
  this report.
