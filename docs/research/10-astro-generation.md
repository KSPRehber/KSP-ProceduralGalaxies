# Astrophysical procedural generation models

## TL;DR

- **Generate in real astrophysical units, then convert to KSP units in one final step.** Published relations (IMF, mass-luminosity, frost line, habitable zone, Hill stability) then apply unchanged. A separate `KspMapper` applies scale factors and KSP clamps.
- **Copy Squad's scaling, not a new one.** Kerbol radius is 261,600 km (about 0.376 R☉), planets are about 1/10 real size with surface gravity kept near 1 g, and Kerbin orbits at about 0.091 AU. Kerbol GM is about 1/113 of the Sun's, but that figure and the Kerbin SMA come from memory and are UNVERIFIED.
- **Use a hash-addressed hierarchy.** `seed(galaxy) -> sector(ix,iy,iz) -> star k -> planet n -> moon m`, with a salt for each attribute and a positional integer hash. Never use `System.Random` streams that cross levels, and never `string.GetHashCode`. Store `generatorVersion` in the save, and key the delta layer (favourites, renames) by address string.
- **Physical pipeline:** exponential disc + bulge + log-spiral arms -> Poisson star count per sector -> Kroupa IMF -> age and [Fe/H] from position -> main-sequence or evolved state -> Eker 2018 L/R/Teff -> mass-dependent multiplicity (Raghavan 2010) -> planets (frost line, Fischer & Valenti metallicity factor, spacing of at least 10 mutual Hill radii, Chen & Kipping mass-radius) -> moons clamped to the KSP SOI -> atmospheres from the cosmic-shoreline heuristic.
- **KSP uses the Laplace SOI `a(m/M)^0.4`, which is much smaller than the Hill sphere.** Clamp moon placement by SOI. Recompute SOI and Hill sphere yourself when re-skinning pool bodies. Kopernicus only recomputes them behind a config option or when they are not set explicitly.
- **Per-star light state is global and has more parts than it seems.** On every system hand-off, reset `PhysicsGlobals.SolarLuminosityAtHome`, `PhysicsGlobals.SolarInsolationAtHome` and the private `solarLuminosity` field (Kopernicus sets it to `4π·a_home²·SolarLuminosityAtHome`). Never set luminosity to 0. Multi-star flux in Kopernicus also needs a `FlightIntegrator.CalculateSunBodyFlux` override (through ModularFlightIntegrator; a standalone mod would need Harmony).
- **Names:** `CelestialBody.displayName` is get-only and `bodyName` is a key used everywhere. Keep pool `bodyName`s fixed. Renames need a display-layer patch, for example on `GetDisplayName()`; that mechanism is UNVERIFIED.
- **Determinism:** make discrete decisions from integer hash bits, quantise continuous outputs, store the materialized values of visited systems, and run golden-value tests on Windows and Linux. Cross-OS libm drift under KSP's Mono is UNVERIFIED but plausible.
- **Floating point:** never feed interstellar distances to Unity or physics. Keep galaxy positions as a sector index plus a double offset, and re-centre the materialized system on its star.
- **Binary stars:** patched conics cannot do mutual orbits. Use either a primary-root S-type layout or Kopernicus's proven "barycenter" pattern (an invisible massive CelestialBody that the stars orbit).

---

Scope: the algorithms and data needed to generate a plausible galaxy and its star systems from a seed, scaled for KSP 1.12.5, and the KSP-side constraints the generated numbers must meet. Every claim has its source next to it. Anything not confirmed from a primary source is marked **UNVERIFIED**. This report merges the original research with a fact-check pass: refuted claims are corrected, and the items the fact-check found missing have been added (marked *[added in fact-check]*).

Sources read:
- Kopernicus source, cloned to `/tmp/claude-0/research-clones/Kopernicus` (github.com/Kopernicus/Kopernicus).
- Sigma Dimensions source, cloned to `/tmp/claude-0/research-clones/SigmaDimensions` (github.com/Sigma88/Sigma-Dimensions).
- The KSP API mirror at kspmoddinglibs.github.io/KSPDocsSite.
- The Kopernicus wiki.
- The astrophysics papers cited below, mostly read through arXiv abstracts and secondary citations.

wiki.kerbalspaceprogram.com blocked automated fetches (Anubis bot protection), so the stock orbital values below are from memory and are marked as such.

---

## 1. Seeded hierarchical generation that stays stable

### 1.1 Principles
- **Use positional (counter-based) hashing, not stateful RNG chains.** Squirrel Eiserloh's GDC 2017 talk "Math for Game Programmers: Noise-Based RNG" introduced Squirrel3. Its successor, SquirrelNoise5, fixed a weakness that Peter Schmidt-Nielsen found. The hash is `(int position, uint seed) -> uint`. Multi-dimensional input is folded with large primes, for example `x + PRIME1*y + PRIME2*z` with 198491317 and 6542989 (community ports: https://gist.github.com/kevinmoran/0198d8e9de0da7057abe8b8b34d50f86, https://docs.rs/crate/squirrel-rng/0.4.0/source/src/lib.rs, https://www.npmjs.com/package/squirrel-noise-5). The authoritative constants are **UNVERIFIED**; check them against Eiserloh's release.
- **Elite Dangerous Stellar Forge** runs in every client and "can build a system from its coordinates alone". It takes mass distribution, sector age regions and stellar-lifetime equations as inputs (https://forums.frontier.co.uk/threads/discovery-scanner-1-creating-a-galaxy-with-dr-anthony-ross.389620/page-2; https://80.lv/articles/generating-the-universe-in-elite-dangerous/).
- **Elite's naming encodes the generation address.** The pattern is `[Sector] [L1][L2]-[L3] [masscode][N]-[index]`. The mass code is the boxel's (octree cell's) starting mass, not the star's mass, and the index is zero-based (community decoding: https://forums.frontier.co.uk/goto/post?id=8727365, https://forums.frontier.co.uk/threads/rv-sonnenkreis-decoding-universal-cartographics.196297/page-18). This pattern is worth copying: the name is the address.
- **SpaceEngine** seeds each planet from its parent star's properties (https://medium.com/inner-worlds/inner-worlds-i-vladimir-romanyuk-the-space-engineer-276fccfc36dc). It has a documented artefact: planets alternate terrestrial, gas giant, terrestrial, gas giant (https://en.wikipedia.org/wiki/SpaceEngine). Test the generator for statistical artefacts like this.

### 1.2 Stability rules for this mod
1. **Address scheme.**
   - Galaxy seed `G`. Sector `S = (ix, iy, iz)` on a fixed grid, for example 10 pc cells in real units.
   - `sectorSeed = H(G, ix, iy, iz, SALT_SECTOR)`.
   - `starSeed = H(sectorSeed, k, SALT_STAR)`.
   - Planet `n`: `H(starSeed, n, SALT_PLANET)`, and so on for moons.
   - Each attribute gets its own salt, for example `H(starSeed, SALT_MASS)`. Adding a new attribute then never shifts existing ones.
2. **Never consume a shared stream in variable-length loops.** Each planet derives its values from `(starSeed, n)`.
3. **Version the generator.** Store `generatorVersion` in the save, and keep old code paths or migrate the delta layer by address.
4. **Key the delta layer by address string**, for example `G/123,-4,7/s3/p2`.
5. **Make discrete decisions from integer hash bits** (`hash % N`, `hash < threshold`), not from float thresholds (see section 11).
6. **Avoid these APIs:**
   - `System.Random`: its algorithm is a runtime implementation detail.
   - `UnityEngine.Random`: main-thread only, with global state.
   - `string.GetHashCode()`.
   - Instead, use a hand-written 64-bit mixer. The SplitMix64 constants below match Vigna's reference `splitmix64.c` from memory but were not fetched (**UNVERIFIED**; check them against https://prng.di.unimi.it/splitmix64.c).

```csharp
// Counter-based hash -> uniform double in [0,1). Pure, thread-safe, allocation-free.
static ulong Mix64(ulong z) {               // SplitMix64 finalizer (verify constants vs reference impl)
    z += 0x9E3779B97F4A7C15UL;
    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
    z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
    return z ^ (z >> 31);
}
static ulong H(ulong seed, long a, long b = 0, long c = 0, ulong salt = 0)
    => Mix64(seed ^ Mix64((ulong)a ^ Mix64((ulong)b ^ Mix64((ulong)c ^ salt))));
static double U01(ulong h) => (h >> 11) * (1.0 / (1UL << 53));
```

---

## 2. Galaxy morphology and stellar density

### 2.1 Disc and bulge density
- **Milky Way discs** (Bland-Hawthorn & Gerhard 2016, https://arxiv.org/abs/1602.07702; secondary source https://arxiv.org/pdf/2108.10413):
  - Thin disc: h_R = 2.6 ± 0.5 kpc, h_z = 0.30 ± 0.05 kpc.
  - Thick disc: h_R = 2.0 ± 0.2 kpc, h_z = 0.9 ± 0.2 kpc.
  - The review says the scale length itself is uncertain, somewhere in 2–4 kpc.
- Model:
  ```
  ρ_disc(R,z) = ρ0 · exp(-R/h_R) · sech²(z/(2 h_z))      [or exp(-|z|/h_z)]
  ρ_thick     = f_thick · ρ0 · exp(-R/h_R,T) · exp(-|z|/h_z,T)
  ρ_bulge(r)  ∝ exp(-(r/r_b)^(1/n))   (Sérsic-like) or a triaxial bar
  ```
  f_thick (about 4–12% locally) and the bulge parameters are **UNVERIFIED**.
- **Local density** is about 0.1 stars/pc³ (**UNVERIFIED**). A 10 pc cube therefore holds about 100 stars, which is a good sector size for the UI.
- **Ellipticals:** Sérsic or de Vaucouleurs profile (n = 4) with an axis ratio, no arms, old ages and higher metallicity (**UNVERIFIED** parameters).

### 2.2 Spiral arms
- **Log spiral** r = a·e^(bθ), with pitch tan φ = b. Milky Way pitch is about 10–14° (**UNVERIFIED**). Modulate density with m arms:
  ```
  Δθ = ((θ - ln(R/R0)/tan φ - 2πj/m) mod 2π)
  ρ *= 1 + A_arm · exp(-Δθ²/(2σ²))
  ```
  Use higher arm contrast for young stars and lower for old ones.
- **Ringermacher & Mead 2009:** r(φ) = A / log[B·tan(φ/2N)]. One formula covers barred and unbarred spirals, and its pitch is not constant (MNRAS 397, 164; https://arxiv.org/abs/0908.0892). The formula was extracted from a garbled PDF, so check it against the paper.
- **Density-wave rendering (Lin–Shu / Kalnajs, beltoforion):** draw stars on ellipses whose eccentricity and tilt grow with radius. The arms emerge from the ellipses overlapping and do not wind up when animated (https://beltoforion.de/en/spiral_galaxy_renderer; https://arxiv.org/pdf/physics/0702137). This suits the GPU point-sprite LOD.

### 2.3 Galaxy scale for gameplay
- **Keep the galaxy in real units** for density and statistics.
- **Scale interstellar distance separately** with a configurable `interstellarScale`. Interstellar travel is a hand-off, not a KSP orbit.
- **Store positions as an `int` sector index plus a `double` local offset.** A double at 10¹⁷ m has an ULP of about 16 m: fine for data, never for physics.

---

## 3. Stellar population

### 3.1 Initial mass function
- **Kroupa 2001**, ξ(m) ∝ m^(−α) (https://arxiv.org/abs/astro-ph/0102155; IMF package paper https://arxiv.org/pdf/2607.26007):
  - α = 0.3 ± 0.7 for 0.01–0.08 M☉.
  - α = 1.3 ± 0.5 for 0.08–0.5 M☉.
  - α = 2.3 ± 0.3 above 0.5 M☉.
  - Watch the sign conventions between papers.
- **Chabrier 2003:** log-normal with m_c = 0.079 M☉ and σ = 0.69 below 1 M☉, and m^(−2.3) above (x = 1.3 in dN/dlog m) (https://arxiv.org/abs/astro-ph/0304382; https://pimf.readthedocs.io/en/latest/_sources/functional_forms/chabrier.md).
- **Sampling:** pick a segment by its integrated weight, then invert the CDF analytically inside it. Use one uniform from `H(starSeed, SALT_MASS)`.
  ```csharp
  // inverse CDF for one power-law segment p(m) ∝ m^-a on [m0,m1], a != 1
  static double SamplePL(double u, double m0, double m1, double a) {
      double k = 1 - a;
      return Math.Pow(Math.Pow(m0, k) + u * (Math.Pow(m1, k) - Math.Pow(m0, k)), 1.0 / k);
  }
  ```
  Keep ξ continuous at the breaks by multiplying each segment's coefficient by `m_break^(α_next − α_prev)`.
- **Brown dwarfs:** about 0.2–0.3 per star (**UNVERIFIED**). They can be dim "stars" or rogue bodies. Cap stellar masses at about 100–150 M☉.
- **Sanity check by spectral class** (main sequence): M ≈ 76%, K ≈ 12%, G ≈ 7.6%, F ≈ 3%, A ≈ 0.6%, B ≈ 0.13%, O ≈ 3×10⁻⁵ % (Wikipedia "Stellar classification"; **UNVERIFIED**).

### 3.2 Spectral class boundaries (Teff)
O > 30,000 K; B 10,000–30,000 K; A 7,500–10,000 K; F 6,000–7,500 K; G 5,200–6,000 K; K 3,700–5,200 K; M 2,400–3,700 K (textbook values, **UNVERIFIED**). For subclasses, use the Pecaut & Mamajek dwarf table (**UNVERIFIED**, not fetched).

### 3.3 Mass to luminosity, radius, temperature and lifetime
- **Preferred: Eker et al. 2018**, built from 509 detached eclipsing-binary components (MNRAS 479, 5491; https://arxiv.org/abs/1807.02568).
  - The mass–luminosity relation is a six-piece power law. Its predecessor (Eker 2015) broke at 1.05, 2.4 and 7 M☉ over 0.38–32 M☉.
  - The mass–radius relation covers 0.179–1.5 M☉.
  - No metallicity term.
  - **Coefficients not extracted.** Take them from the paper's tables.
- **Fallback textbook relations** (**UNVERIFIED**):
  ```
  L/L☉ = 0.23 M^2.3 (M<0.43) | M^4 (0.43–2) | 1.4 M^3.5 (2–55) | 32000 M (≥55)
  R/R☉ ≈ M^0.8 (M<1),  M^0.57 (M≥1)
  Teff = 5772 K · (L/R²)^(1/4)       (Stefan–Boltzmann; always derive T from L and R)
  t_MS ≈ 10 Gyr · M^-2.5
  ```
- **Evolution:**
  - If age > t_MS, the star is a remnant: white dwarf below about 8 M☉, neutron star at about 8–20 M☉, black hole above that (**UNVERIFIED** thresholds).
  - Stars near 0.9–1.1 t_MS are subgiants or giants. They are rare by number but dominate the visible sky, so prioritise them in the LOD.
  - Stellar Forge reportedly models the whole stellar lifecycle (community theory: https://forums.frontier.co.uk/threads/theory-stellarforge-tracks-stars-through-their-entire-lifecycle.621311).

### 3.4 Ages and metallicity
- **Ages:**
  - Thin disc: 0–10 Gyr, younger in the arms.
  - Thick disc: 8–12 Gyr.
  - Bulge and halo: 10–13 Gyr.
- **Metallicity:**
  - [Fe/H] gradient about −0.06 dex/kpc, with σ ≈ 0.2.
  - Thick disc about −0.5, halo about −1.5.
- All of these are **UNVERIFIED** textbook values.
- Metallicity feeds giant-planet occurrence and the binary fraction.

### 3.5 Multiplicity
- **Raghavan et al. 2010** (454 solar-type stars within 25 pc; https://chara.gsu.edu/files/papers/2010_Raghavan_ApJ_190_1.pdf):
  - 56 ± 2% single, 33 ± 2% binary, 8 ± 2% triple, 3 ± 1% quadruple or higher.
  - Multiplicity frequency about 46%.
  - Binary fraction 66 ± 7% at [Fe/H] −0.9 to −0.4, and 39 ± 3% at −0.3 to +0.4.
  - Period distribution log-normal, mean log P ≈ 5.03 d, σ ≈ 2.28 (**UNVERIFIED** numbers).
- **Mass dependence** (Duchêne & Kraus 2013, https://arxiv.org/pdf/1403.1907): about 25–30% for M dwarfs, about 45% for FGK, over 70% for OB (**exact values UNVERIFIED**).
- **KSP representation.** Patched conics has no mutual orbits. Options:
  - **(a) Primary as root.** The secondary is a CelestialBody with `isStar = true` orbiting the primary, and planets orbit the primary (S-type).
  - **(b) Kopernicus "barycenter" pattern** *[added in fact-check]*. In Kopernicus the `barycenter` flag only disables scaled-body colliders, deactivates the `scaledBody` and hides the body from the map, R&D and target buttons. It is an invisible massive body: a normal CelestialBody on a Keplerian orbit, with the stars orbiting it (Kopernicus `Injector.cs:414-421`, `RuntimeUtility.cs:644-757`, `Configuration/Body.cs:87-94`). This is a proven pattern for a binary root. The two stars still do not attract each other; they each orbit the hidden mass.
  - **(c) Very tight pairs** (P under a few days): merge them into one root mass for physics and render two visual-only stars. P-type planets then orbit the merged root.
  - **(d) Wide binaries** (over about 1000 AU): treat them as separate data-model systems joined by a hand-off.
- **S-type stability:** keep planets inside about 1/3 of the binary periastron (Holman & Wiegert 1999; **UNVERIFIED**).

### 3.6 Star colour from temperature
- **Method:** integrate the Planck spectrum against the CIE 1931 2° colour-matching functions. Mitchell Charity's table uses a D58 white point so the Sun looks white (summary: https://jila.colorado.edu/%7Eajsh/colour/Tspectrum.html; vendian.org returned 503).
- **Caveats:**
  - Real spectra deviate from blackbodies (https://ui.adsabs.harvard.edu/abs/2021AN....342..578H/abstract).
  - Brown dwarfs are perceived as violet (https://ui.adsabs.harvard.edu/abs/2021RNAAS...5..201C).
- **Cheap fit:** Tanner Helland's approximation for 1000–40000 K (https://tannerhelland.com/2012/09/18/convert-temperature-rgb-algorithm-code.html).
- **Unity API:** `Mathf.CorrelatedColorTemperatureToRGB(float kelvin)` exists in Unity 2019.4 (confirmed: https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Mathf.CorrelatedColorTemperatureToRGB.html). It is a Unity API, so do not call it from background threads.
- **Recommendation:** embed a precomputed 256-entry LUT (log T from 1000 to 50,000 K).

---

## 4. Planetary systems

### 4.1 Occurrence
- **Small planets, measured rates** (corrected in fact-check):
  - **Fressin et al. 2013:** 16.5 ± 3.6% of FGK stars have at least one Earth-size planet (0.8–1.25 R⊕) with P up to 85 d (https://www.arxiv.org/abs/1301.0842). The earlier "14.9% for P < 50 d" figure was not confirmed and has been removed.
  - **Petigura, Marcy & Howard 2013 (ApJ):** 15.1 (+1.8/−2.7)% for 1–2 R⊕ with P of 5–50 d (https://www.arxiv.org/pdf/1304.0460).
  - **Petigura et al. 2013 (PNAS):** about 22% of Sun-like stars have Earth-size planets in the habitable zone (https://pmc.ncbi.nlm.nih.gov/articles/PMC3845182).
  - The earlier "0.86 planets per star with 0.5–4 R⊕" figure could not be found and has been removed.
- **Small planets, other estimates:**
  - About 30 ± 3% of Sun-like stars host Kepler-like multi-planet systems (https://arxiv.org/pdf/1802.09526; author attribution not confirmed).
  - About 0.77 planets per star in one Q1–Q16 analysis (https://arxiv.org/pdf/1406.6048).
- **Gameplay:** nearly every star gets planets. Draw N from 0–12, with a mean of 4–6 for FGK.
- **Giants vs metallicity:**
  - Fischer & Valenti 2005: P(giant) = 0.03 × 10^(2.0·[Fe/H]) for FGK stars with P under about 4 yr (ApJ 622, 1102; via https://arxiv.org/pdf/1605.04310, https://arxiv.org/pdf/1911.05830).
  - Johnson et al. 2010 found an exponent of 1.2 ± 0.2.
  - Giant occurrence also scales with stellar mass (**UNVERIFIED** scaling).
- **Hot Jupiters:** about 0.5–1% of FGK stars (**UNVERIFIED**).

### 4.2 Frost line
- Hayashi 1981 puts the 170 K line at about 2.7 AU for the Sun (https://arxiv.org/pdf/astro-ph/9911390; https://en.wikipedia.org/wiki/Frost_line_(astrophysics)).
- Scaling: **a_snow ≈ 2.7 AU·(L/L☉)^(1/2)**, using the young star's luminosity.
- Caveats: the sublimation temperature can be as low as about 145 K (Podolak & Zucker 2004), and optically thick discs move the line inward.
- Placement: rocky planets inside a_snow, giants at 1–3 a_snow, ice giants beyond.

### 4.3 Spacing and architecture
- **Titius–Bode-like spacing** (Bovaird & Lineweaver 2013): a_n = a_0·C^n with C ≈ 1.5–2 (MNRAS 435, 1126; https://arxiv.org/abs/1304.3341; tests at https://arxiv.org/pdf/1405.2259).
- **Mutual Hill radius:**
  ```
  R_H,m = [(m1+m2)/(3 M*)]^(1/3) · (a1+a2)/2 ;  Δ = (a2 - a1) / R_H,m
  ```
  - Chambers, Wetherill & Boss 1996: systems with Δ < 10 are virtually always unstable (via https://arxiv.org/pdf/1907.07773).
  - The two-planet Hill limit is 2√3 ≈ 3.46 (Gladman 1993).
  - Δ ≈ 7–9 gives stability over 10 Gyr (https://arxiv.org/pdf/1309.6861).
  - **Use Δ_min = 10–12.** Apply it to periapsis and apoapsis distances, not to a. Push out any TB slot that violates it.
- **Eccentricity:** Rayleigh with σ ≈ 0.02–0.05 for compact multi-planet systems, σ ≈ 0.2–0.3 for lone giants. Mutual inclinations about 1–2° (**UNVERIFIED** σ values).
- **Masses by zone:**
  - Inner zone: log-uniform 0.05–10 M⊕.
  - Giants: log-normal around 0.3–3 M_J.
  - Ice giants: 5–30 M⊕.
- **Mass to radius (Chen & Kipping 2017 "Forecaster"):** R ∝ M^0.28 (Terran), M^0.59 (Neptunian), M^−0.04 (Jovian), M^0.88 (stellar) (ApJ 834, 17; https://arxiv.org/abs/1603.08614).
  - Breakpoints of about 2 M⊕, 0.4 M_J and 0.08 M☉ are **UNVERIFIED**; read Table 1 of the paper.
  - Rocky planets up to about 4.3 R⊕ have been observed (https://arxiv.org/pdf/2311.12593).
  - Kopernicus has a gas-giant mass-from-radius `FloatCurve`, `Utility.GasGiantMassFromRadius` (`src/Kopernicus/Utility.cs`).
- **Planet types:**

  | Type | Condition (real units) |
  |---|---|
  | Lava / hot rocky | rocky, T_eq > ~1000 K |
  | Rocky | M < ~2 M⊕, inside a_snow |
  | Ocean | rocky, T_eq 270–350 K with an atmosphere, or icy and migrated inward |
  | Ice world | M < ~2 M⊕, beyond a_snow |
  | Mini-Neptune / ice giant | 2–30 M⊕ |
  | Gas giant | > ~50 M⊕ |
  | Hot Jupiter | gas giant at a < 0.1 AU |

  Equilibrium temperature: `T_eq = Teff · sqrt(R*/(2a)) · (1 − A)^(1/4)`.
- **Habitable zone (Kopparapu et al. 2013):** S_eff = S_eff☉ + aT + bT² + cT³ + dT⁴, with T = Teff − 5780 K, valid for 2600–7200 K.
  - The 2013 boundaries: recent Venus 1.78, runaway greenhouse 1.04, moist greenhouse 1.01, maximum greenhouse 0.35, early Mars 0.32 (https://pmc.ncbi.nlm.nih.gov/articles/PMC4156685).
  - Later-revised values: inner edge 1.107, outer edge 0.356 (https://arxiv.org/pdf/2301.13836; also https://arxiv.org/pdf/1608.06772).
  - Distance: d = sqrt(L/S_eff) AU.
  - **Take a, b, c, d from Table 3 of the original paper**, because secondary sources disagree on them.

### 4.4 Moons
- **Stability limits:** prograde moons within about 0.5 R_Hill, retrograde within about 0.9 R_Hill (Domingos et al. 2006; **UNVERIFIED**).
- **The KSP SOI is the binding limit** (section 9.2): `a_moon(1+e) + SOI_moon < f·SOI_parent`, with f ≈ 0.5–0.7.
- **Counts:**
  - Gas giants: 2–8 moons. Regular satellite systems carry about 10⁻⁴ of the planet's mass (Canup & Ward 2006; **UNVERIFIED**).
  - Rocky planets: 0–2.
  - Optionally add small captured irregular moons.
- **Roche limit:** fluid d_Roche ≈ 2.44 R_p(ρ_p/ρ_m)^(1/3) (**UNVERIFIED**). A moon inside it becomes a ring instead.

### 4.5 Rings and belts
- **Rings:**
  - About 50% of gas giants get one, placed between about 1.1 R_p and d_Roche.
  - KSP has no stock rings. Kopernicus implements them as a mesh component (`src/Kopernicus/Components/Ring.cs`: `rotationPeriod`, `innerShadeRotationPeriod`, `lockRotation`, confirmed). This mod needs its own.
  - Rings are visual only, with no collision.
- **Asteroid belts:**
  - Place one at 0.5–0.8 of the innermost giant's a, and a Kuiper analogue at 1.5–2 times the outermost giant's a.
  - Kopernicus replaces stock asteroid spawning (`RuntimeUtility/DiscoverableObjects.cs`). Its spawn interval scales as `Interval / Mathf.Min(TimeWarp.CurrentRate, 50)` (line 341, confirmed).

### 4.6 Atmospheres
- **Cosmic shoreline** (Zahnle & Catling 2017): I ∝ v_esc⁴ (ApJ 843, 122; https://arxiv.org/abs/1702.03386).
  - A 3D extension finds p ≈ 5.9 (https://arxiv.org/html/2507.02136).
  - Heuristic: `hasAtm = log(I/I⊕) < 4·log(v_esc/v_esc,⊕) + offset + noise`, using real-unit v_esc.
- **Surface pressure:** log-normal by type: Mars 0.006 bar, Earth 1 bar, Venus 90 bar, Titan-like 1.5 bar.
- **Scale height:** `H = R_gas·T/(μ g)`, with μ = 0.029, 0.044 or 0.0023.
- **KSP fields** (https://kspmoddinglibs.github.io/KSPDocsSite/class_celestial_body.html):
  - `atmospherePressureSeaLevel` (kPa, default 101.325).
  - `atmosphereTemperatureSeaLevel` (288).
  - `atmosphereMolarMass` (0.0289644).
  - `atmosphereAdiabaticIndex` (1.4; about 1.3 for CO₂, about 1.45 for H₂).
- **Oxygen:** `bool atmosphereContainsOxygen` (default false) is a confirmed `CelestialBody` field (corrected in fact-check; it was marked UNVERIFIED). Set it only for HZ ocean worlds, and rarely (about 5–10%).

---

## 5. Naming

1. **Catalogue designations** are derived from the address and never stored: `PGx-<sectorCode> <massLetter><index>`.
   - Planets get b, c, d… by semi-major axis; moons get I, II…
   - Encode the sector in base-26, as Elite does, so names decode back to coordinates.
2. **Proper names** for some systems:
   - Use per-culture syllable tables (onset, nucleus, coda) with Kerbal-flavoured endings (-bin, -ol, -mo, -dun), or an order-2/3 Markov chain trained at build time and shipped as a table.
   - Pick the culture region from low-frequency 3D noise over sector coordinates.
   - Check names against a profanity blocklist and against stock names.
   - Minimal reference: BBC Elite (https://elite.bbcelite.com/deep_dives/generating_system_data.html, https://elite.bbcelite.com/deep_dives/galaxy_and_system_seeds.html).
3. **User renames** go into the delta layer. *[corrected in fact-check]*
   - `CelestialBody.displayName` is a get-only property ("the Celestial Body name that is used in UI"). `GetDisplayName()` and `RevealDisplayName()` also exist (API page above).
   - So renames cannot be a simple assignment. They need a patch, for example a Harmony postfix on `GetDisplayName()` or overriding the backing localized-name source. The exact mechanism and whether every UI path honours it are **UNVERIFIED**.
   - Never change pool `bodyName` at runtime (section 11).

---

## 6. Per-star pipeline checklist

```
m  <- IMF(u_mass)                         [M☉]
age<- AgeModel(position, u_age)            [Gyr]
Z  <- MetallicityModel(position, age, u_Z) [dex]
if age > tMS(m): evolve -> WD/NS/BH/giant
else: L,R,T <- Eker2018(m)  (optional brightening ×(1+0.4·age/tMS), UNVERIFIED)
color <- LUT(T)
multiplicity <- f(m, Z, u_mult)
planets <- MS/WD hosts; giants weighted by 10^(2[Fe/H]) and by m
```

---

## 7. KSP stock reference values (the scale template)

| Quantity | Stock | Real | Ratio |
|---|---|---|---|
| Kerbol radius | 261,600 km (`IsStockBody`: `Sun 261600000`) | 695,700 km | ≈ 0.376 |
| Kerbol GM | ≈ 1.1723×10¹⁸ m³/s² (**memory, UNVERIFIED**) | 1.3271×10²⁰ | ≈ 1/113 |
| Kerbin radius | 600 km | 6371 km | ≈ 0.094 |
| Kerbin g | 1 g | 1 g | 1 |
| Kerbin SMA | ≈ 13,599,840,256 m (**memory, UNVERIFIED**) | 1.496×10¹¹ m | ≈ 0.091 |
| Kerbin SOI | ≈ 84,159 km (**memory, UNVERIFIED**) | | |
| Kerbin atmosphere | 70 km (**memory, UNVERIFIED**) | ~100 km | 0.7 |
| Jool radius | 6,000 km | 69,911 km | ≈ 0.086 |
| Gilly radius | 13 km (smallest stock PQS body) | | |
| Home solar flux | 1360 W/m² (`1360 / PhysicsGlobals.SolarLuminosityAtHome`, `KopernicusSolarPanel.cs:561,591`) | 1361 | 1 |

The radii are confirmed in `/tmp/claude-0/research-clones/Kopernicus/src/Kopernicus/Utility.cs:124,136,140,164`. The check compares against `value * rescaleFactor`, not the raw value. Dump the unverified rows in-game.

**Recommended conversion** (configurable):
```
a_KSP   = a_real · s_orbit          (s_orbit = 0.0909: 1 AU -> 13.6 Gm)
R_KSP   = R_real · s_radius         (0.1 planets/moons; stars 0.376 like Kerbol)
GM_KSP  = planets: g_real · R_KSP²  (preserve surface gravity -> density ×10)
          stars:   GM_real / 113    (P scales by sqrt(s_orbit³·113) ≈ 0.29)
L_KSP   = L_real · s_orbit²         (keeps 1360 W/m² at the 1-AU equivalent)
atmDepth= recompute from scale height in KSP gravity, then clamp (or ×~0.7)
rot     = real-ish periods × dayLength factor ~0.25–1 (Kerbin 6 h)
```

**Sigma Dimensions as a template** *[corrected in fact-check]*. It exposes separable knobs (`/tmp/claude-0/research-clones/SigmaDimensions/README.md:65-178`):
- `Resize`: radius.
- `Rescale`: SMA; also adjusts SOI and rings.
- `Atmosphere`: atmosphere height.
- `atmoASL`: sea-level **pressure**, not height (the original report was wrong here).
- `atmoTopLayer`: multiplies height and extends or trims the curves.
- `dayLengthMultiplier`, `geeASLmultiplier`, `landscape`, `lightRange`, `scanAltitude`.

Planet GM comes from surface gravity because gameplay needs a GeeASL of 0.1–3 g. Real densities with s_radius = 0.1 would give one tenth of the gravity. Stock Kerbin's density is about 58,000 kg/m³ (**UNVERIFIED**).

---

## 8. Data model for one generated body (real units, before mapping)

```
BodyData {
  string address; ulong seed; int generatorVersion;
  BodyKind kind (Star, WD, NS, BH, GasGiant, IceGiant, Rocky, Ocean, Ice, Lava, Moon, Dwarf);
  double massKg, radiusM, albedo, Teq, rotationPeriodS, axialTiltDeg;
  bool tidallyLocked;
  Orbit { a, e, i, LAN, argPe, meanAnomalyAtEpoch, epoch }
  Atmosphere? { P0_kPa, T0_K, molarMass, gamma, scaleHeightM, hasOxygen }
  Ocean?; Rings? { inner, outer, colorSeed }; Belts[]
  Star? { L_W, Teff, spectralClass, color, ageGyr, FeH }
}
```
The mapping onto the KSP `Orbit` constructor (inclination, eccentricity, semiMajorAxis, LAN, argumentOfPeriapsis, meanAnomalyAtEpoch, epoch, body) is **UNVERIFIED**. Check the API `Orbit` page.

---

## 9. KSP-specific constraints on generated values

Member names are from https://kspmoddinglibs.github.io/KSPDocsSite/class_celestial_body.html unless noted otherwise. The following were all confirmed there:
- `hasSolidSurface` (a stock bool member, not a Kopernicus addition).
- `hillSphere`.
- `timeWarpAltitudeLimits`.
- `resetTimeWarpLimits()`.
- `CBUpdate()`, whose doc comment reads "update rotation before position".
- `GetDensity`.
- `minOrbitalDistance` (default 100000).
- `inverseRotThresholdAltitude` (15000f).
- `rotationPeriod` (0).
- `isStar` (false).
- `bodyName` ("Unnamed").
- `atmosphereUsePressureCurve` (false).

### 9.1 Mass and gravity fields must be set together
- **Fields:** `Radius`, `Mass`, `gravParameter`, `GeeASL`, `gMagnitudeAtCenter`.
- **Kopernicus treats `gravParameter` as authoritative** (https://kopernicuswiki.github.io/main/Properties.html). `PropertiesLoader.cs:113` does `Value.gMagnitudeAtCenter = Value.gravParameter = value`, and the GeeASL setters (lines 603-616) use 9.80665.
- **The g0 = 9.80665 vs 9.81 mix is real but context-specific** *[clarified in fact-check]*:
  - `Injector.cs:477-479` (`GeeASL = Mass*(6.67408E-11/9.80665)/rsq; gMagnitudeAtCenter = GeeASL*9.80665*rsq; gravParameter = gMagnitudeAtCenter`) runs only for non-solid, non-star bodies whose mass comes from `GasGiantMassFromRadius`.
  - `Injector.cs:493` (`gravParameter = GeeASL * 9.81 * R²`) runs only in the rescale/RealWorldSize path, when gpm is outside 0.99–1.01 and `UseOlderRWScalingLogic` is false.
  - These are Kopernicus rescale paths, not general stock behaviour.
- **Lesson:** pick one constant, recompute all four fields together, and set Mass = GM/G.

### 9.2 SOI and Hill sphere: KSP uses the Laplace SOI
- **Kopernicus formulas** (`RuntimeUtility.cs:215-220, 558-565`, confirmed):
  ```
  sphereOfInfluence = a · (M_body/M_parent)^0.4
  hillSphere        = a·(1−e) · (M_body/(3(M_parent+M_body)))^(1/3)
  ```
- **When those lines run** *[clarified in fact-check]*:
  - Lines 215-220 only run behind `KopernicusConfig.RecomputeSOIAndHillSpheres`, which also drives a periodic timer (`hillSphereRecomputeTimer > 8725`, lines 260-281).
  - Lines 558-565 only run when the body config has no explicit `sphereOfInfluence` or `hillSphere` (`body.Has(...)`).
  - Stock's own recompute behaviour after runtime edits is **UNVERIFIED**; check decompiled `CelestialBody.Start` and `CBUpdate`, or KSPCommunityFixes.
  - **Recompute both values yourself on every re-skin.**
- **Root star:** `sphereOfInfluence` defaults to `+Infinity`, which is right for the root.
- **Constraints:**
  - Moon: `a(1+e) + SOI_moon < ~0.6·SOI_parent`.
  - Siblings must not overlap: `a_i(1−e_i) − SOI_i > a_j(1+e_j) + SOI_j`.
  - SOI must be larger than R + atmosphere + `minOrbitalDistance`.
  - Hill-based placement must be clamped by SOI.

### 9.3 Rotation, tidal locking, synchronous orbit, reference frames
- **Fields:** `rotationPeriod`, `rotates`, `tidallyLocked`, `initialRotation`, `angularVelocity`, `inverseRotThresholdAltitude`. *[corrected]* Stock also has a bool `solarRotationPeriod` and a double `solarDayLength` (default 0.0) on the API page, so these are not Kopernicus-only. Their stock semantics, for example whether the bool marks `rotationPeriod` as solar, are **UNVERIFIED**; research them before use.
- **Sidereal vs solar:**
  - Kopernicus converts with `sidereal = solar·P/(P + solar)` and `solar = sidereal·P/(P − sidereal)` (`Utility.cs:63-84`, confirmed). P is negative for inclination > 90° (`SignedOrbitalPeriod`).
  - Generate sidereal periods directly.
- **Tidal locking:** `tidallyLocked = true` with `rotationPeriod = orbit.period`.
  - Lock large close moons, HZ planets around M dwarfs, and FGK planets at a < 0.1 AU.
  - The Gladman 1996 timescale, t_lock ≈ ωa⁶IQ/(3Gm_p²k₂R⁵), is **UNVERIFIED**.
- **Synchronous orbit:** `r_sync = (GM·T²/4π²)^(1/3)` must satisfy R + atmDepth < r_sync < SOI. Reject `T_rot < 1.5·2π·sqrt(R³/GM)`.
- **Frame switch:** `inverseRotThresholdAltitude` switches the reference frame from Surface to Orbit (Kopernicus wiki). It must sit above the atmosphere and below the SOI: `max(atmDepth, kR) + margin`.

### 9.4 Atmosphere
- **Fields:** `atmosphere`, `atmosphereDepth`, `atmospherePressureSeaLevel`, `atmosphereTemperatureSeaLevel`, `atmospherePressureCurve`, `atmosphereTemperatureCurve`, `atmosphereUsePressureCurve`, `atmosphereUseTemperatureCurve`, `atmosphereMolarMass`, `atmosphereAdiabaticIndex`, `GetPressure`, `GetTemperature`, `GetDensity`.
- **Pressure curve:**
  - Build `P(h) = P0·exp(−h/H)` with about 20 keys, tapered to P = 0 with zero slope at `atmosphereDepth`.
  - Depth ≈ 13.8 H (P/P0 ≈ 1e-6). Kerbin then implies H ≈ 5 km (**UNVERIFIED**).
  - FloatCurve keys are floats, which is fine at these altitudes.
- **Clamps** (stock depths Kerbin 70, Eve 90, Laythe 50, Duna 50, Jool 200 km, from memory, **UNVERIFIED**):
  - Rocky planets: 20–120 km.
  - Gas giants: 100–400 km.
  - Also require `atmosphereDepth < SOI − R`, `atmosphereDepth < r_sync − R`, and `timeWarpAltitudeLimits[1] ≥ atmosphereDepth`.
- **Visual shaders:** they read `_atmosphereDepth` (Kopernicus `Components/MaterialWrapper`: `PQSProjectionAerialQuadRelative.cs`, `PQSOceanSurfaceQuad.cs`, `AerialTransCutout.cs`). Update the materials on re-skin, not just the physics fields.

### 9.5 Time-warp limits
- **API:**
  - `CelestialBody.timeWarpAltitudeLimits` (float[], eight ascending values).
  - `TimeWarp.warpRates`, `altitudeLimits`, `physicsWarpRates`, `double GetAltitudeLimit(int i, CelestialBody body)` (https://kspmoddinglibs.github.io/KSPDocsSite/class_time_warp.html, confirmed).
  - What `resetTimeWarpLimits()` does is **UNVERIFIED**.
- **Generation:** `limits[0] = 0`, `limits[1] = max(atmDepth, 0.05R)`, then ×2–×5 steps, all kept below the SOI.

### 9.6 Body radius and PQS
- **Stock range:** smallest PQS body Gilly (13 km), largest body Jool (6000 km). RSS Earth (6371 km) works, but Squad notes precision problems with large planets in camera space (https://www.kerbalspaceprogram.com:443/news/dev-diaries-developer-insights-12-planet-tech).
- **Recommended range:**
  - PQS bodies: 10–3000 km.
  - Gas giants up to about 8000 km: scaled-space only, with `hasSolidSurface = false`.
  - Bodies under 10 km: asteroid vessels.
  - `PQS.maxLevel` (exposed in Kopernicus `Configuration/PQSLoader.cs`) at about 10 + log2(R/600 km) (**UNVERIFIED** heuristic).
- **Terrain relief:** keep it at about 0.5–2% of radius. Sigma Dimensions scales features by `Resize × landscape`.
- **Re-skin cost** *[added in fact-check; UNVERIFIED]*:
  - Re-skinning a pool body changes the PQS mod stack (heightmap and noise mods), the ocean, the materials and the scaled-space mesh. Kopernicus does this at load time, before PQS builds, not at runtime.
  - The cost and safety of rebuilding PQS and regenerating the scaled mesh mid-game have not been measured. Plan for it inside the hand-off scene transition, with no vessels near the bodies. Prototype early and time it.
  - Precompute the scaled-space mesh and texture on the main thread, possibly amortised over frames.

### 9.7 Stars and light *(expanded in fact-check)*
- **Kopernicus replaces the stock Sun.** Stock has one `Sun`. Kopernicus calls `AddComponent<KopernicusStar>`, copies the fields, destroys `Sun.Instance` and sets `Sun.Instance = star` (`RuntimeUtility.cs:351-358`).
- **Per-star globals** (Kopernicus `LightShifter.cs:116-154`, `KopernicusStar.cs:509-562`):
  - `PhysicsGlobals.SolarLuminosityAtHome = solarLuminosity`.
  - `PhysicsGlobals.SolarInsolationAtHome = solarInsolation`. *[added]* This must also be reset per star; the original report missed it.
  - The private `PhysicsGlobals.solarLuminosity` field, written by reflection, is set to **`SolarIntensityAtHomeMultiplier × SolarLuminosityAtHome`**, not a straight copy. The multiplier is a static computed once as `homeBody.orbit.semiMajorAxis² × 4π` (line 139), which turns flux at the home distance into total luminosity.
  - It is never 0: Kopernicus uses a near-zero value "to not freak out MFI" (`LightShifter.cs:148`).
- **Solar panels** normalise with `1360 / SolarLuminosityAtHome` (`KopernicusSolarPanel.cs:561,591`).
- **Multi-star flux** *[added]*:
  - Kopernicus registers `ModularFlightIntegrator.RegisterCalculateSunBodyFluxOverride(KopernicusStar.SunBodyFlux)` (`RuntimeUtility.cs:901`), overriding `FlightIntegrator.CalculateSunBodyFlux`.
  - The override sets the globals for each star and calls `BaseFICalculateSunBodyFlux()`.
  - A standalone mod with no ModularFlightIntegrator dependency needs a Harmony patch on `FlightIntegrator.CalculateSunBodyFlux`. With one star per materialized system, a hand-off-time global reset may be enough, and the patch is only needed if companion stars should heat vessels (**UNVERIFIED** design judgment).
- **Light curves:** regenerate them from Teff and L. LightShifter fields (confirmed, `LightShifter.cs:37-51`): `sunlightColor`, `sunlightIntensity`, `brightnessCurve`, `intensityCurve`, `scaledIntensityCurve`, `ivaIntensityCurve`, `au`.

---

## 10. Orbital-element generation for KSP

- **Recompute periods from GM_KSP:** `P = 2π·sqrt(a³/GM)`. Never scale periods on their own.
- **Epoch:** `epoch = 0` with `meanAnomalyAtEpoch`. Positions then follow deterministically from UT.
- **Inclination:** planets under about 5–10°. Retrograde moons are allowed if the sign convention is handled.
- **Periapsis:** at least R + atmDepth + margin, and above `minOrbitalDistance`.
- **Moons of moons:** avoid them; the SOI shrinks multiplicatively.
- **Stability:**
  - Patched conics never destabilises a system, but Principia (N-body; https://forum.kerbalspaceprogram.com/topic/162200-wip181-191-1101-1110%E2%80%932-1122%E2%80%935-principia%E2%80%94releases-every-new-moon%E2%80%94n-body-and-extended-body-gravitation) would. Use Δ ≥ 10 and avoid near-resonant overlaps.
  - *[added; UNVERIFIED]* Principia builds its own N-body model of the celestial bodies at startup. Changing body masses or orbits at runtime by re-skinning the pool is likely to break or desynchronise it. Principia compatibility probably needs one system per game load or an explicit integration, so treat it as unsupported until tested.

---

## 11. Quirks and gotchas

1. **Floating point at galactic scale.**
   - Rendering and PhysX use 32-bit floats (https://kerbalspaceprogram.com/news/dev-diaries-developer-insights-10-collisions).
   - `FloatingOrigin`: `threshold = 500f`, `velForContinuous = 5000d`, `SetOffset(Vector3d)`, `ResetOffset()`, `ResetTerrainShaderOffset()` (https://kspmoddinglibs.github.io/KSPDocsSite/class_floating_origin.html, confirmed).
   - `Krakensbane`: `altThreshold = 200d`, `altThresholdAlone = 50d`, `MaxV = 5d`, `MaxVSqr = double.MaxValue`, `extraAltOffsetForVel = 100d` (https://kspmoddinglibs.github.io/KSPDocsSite/class_krakensbane.html). *[corrected]* The "700–800 m/s threshold" is a forum figure that the API does not show; **UNVERIFIED**. What `MaxV`/FrameVel mean is also **UNVERIFIED**, so read the decompiled code before relying on either.
   - Double ULP is about 0.002 m at 10¹³ m and about 16 m at 10¹⁷ m. Never use interstellar positions as KSP positions.
2. **Cross-OS libm nondeterminism** (**UNVERIFIED** for KSP's Mono). Use integer-hash decisions, safety margins and quantised outputs, and store materialized values in the save.
3. **Threading.** Background generation must be pure C#. Build `FloatCurve`s, materials and GameObjects on the main thread (FloatCurve wraps `AnimationCurve`; **UNVERIFIED**).
4. **Re-skinning invalidates cached values.** All of these need recomputing:
   - SOI and Hill sphere.
   - `GeeASL`, `gMagnitudeAtCenter`.
   - Time-warp limits.
   - `inverseRotThresholdAltitude`.
   - The `_atmosphereDepth` material parameter.
   - Light curves.
   - `SolarLuminosityAtHome`, `SolarInsolationAtHome` and the private `solarLuminosity`.
   - `CelestialBodyScienceParams.spaceAltitudeThreshold` (default 250000f; Kopernicus rescales it at `Injector.cs:490`).
   - Orbit renderers.
5. **Laplace SOI vs Hill sphere.** Clamp moon orbits by `sphereOfInfluence`.
6. **Sidereal/solar confusion and retrograde sign** (section 9.3). Stock's `solarRotationPeriod`/`solarDayLength` semantics are unverified.
7. **Mixed g0** (9.80665 vs 9.81) in different Kopernicus code paths. Pick one.
8. **The pressure curve must reach 0** at `atmosphereDepth`, and `atmosphereUsePressureCurve` (default false) must be true.
9. **Never set luminosity to 0.**
10. **Body names.** `bodyName` is a key for contracts, science, ScenarioModules and `FlightGlobals.GetBodyByName`. `displayName` is get-only, so renames need a patch (section 5).
11. **Science and contracts** are keyed by body name and biome, so re-skinned pool bodies would merge science across systems. This is a design problem for another topic. `flyingAltitudeThreshold = 18000f` and `spaceAltitudeThreshold = 250000f` should scale with the atmosphere (https://kspmoddinglibs.github.io/KSPDocsSite/class_celestial_body_science_params.html).
12. **Statistical artefacts** (SpaceEngine). Plot generated distributions against target distributions offline.
13. **IMF conventions.** dN/dm vs dN/dlog m differ by 1 in the exponent, so Chabrier's x = 1.3 is α = 2.3.
14. **Kopparapu coefficients:** take them from Table 3 of the paper only.
15. **Young vs current luminosity.** The frost line uses young L; the HZ uses current L.
16. **M-dwarf dominance.** About 75% of stars are M dwarfs. Their HZ is 0.03–0.2 AU, so after scaling the SOI is tiny. Check SOI fit, and weight FGK in the UI rather than in the physics.
17. **Kopernicus `IsStockBody` compares rescaled radii** (`value*rescaleFactor`). Do not rely on stock-radius checks when bodies are re-skinned.

---

## 12. Recommendations

1. **Two stages.**
   - Stage A: a pure C# real-unit generator, testable in a .NET console app with xUnit.
   - Stage B: a `KspMapper` that produces a `MaterializeSpec`, which the main thread applies to the pool.
2. **Scale profile:** `ScaleProfile { s_orbit=0.0909, s_radius=0.1, starGMDivisor=113, starRadiusScale=0.376, dayLengthMult, atmHeightMult, atmPressureMult, interstellarScale }`, with presets "Stock-like", "2.5x" and "10x". Keep height and pressure as separate knobs, as Sigma Dimensions does.
3. **Address-keyed hashing** with per-attribute salts and `generatorVersion` in the save.
4. **10 pc sectors.** Draw the star count as Poisson(ρV) by inverse CDF from one hash, and give each star its own hash for position.
5. **Strategy classes**, one per model: Kroupa, Eker 2018, Raghavan (mass-scaled), Fischer & Valenti, Hayashi, Bovaird–Lineweaver with Δ ≥ 10, Chen–Kipping, Kopparapu, Zahnle–Catling.
6. **KSP validation pass**, in KSP units. Reject and retry with a salt, or clamp.
   - 10 km ≤ R ≤ 3000 km (PQS) or 8000 km (scaled-only).
   - 0.05–3 g for landable bodies.
   - `r_sync > R + atmDepth`.
   - Moon SOI fit; no sibling overlap.
   - `atmDepth < min(SOI − R, r_sync − R)`, and the curve reaches 0.
   - Warp limits monotonic and below the SOI.
   - `inverseRotThresholdAltitude > atmDepth`.
   - Periapsis above R + atmDepth + `minOrbitalDistance`.
7. **Size the pool from the generated distribution** (for example 1–2 stars, about 12 planets, about 30 moons), and make the generator respect it.
8. **Precomputed tables:** Teff→RGB LUT (D58), IMF weights, Markov name tables.
9. **Determinism hygiene:** integer decisions, quantised values, stored materialized values, and golden-value CI on Windows and Linux.
10. **Hand-off sequence:** during the scene transition, with no vessels near the bodies being changed:
    - Set `SolarLuminosityAtHome`, `SolarInsolationAtHome` and the private `solarLuminosity` (using `4π·a_home²` as the multiplier).
    - Update the light curves.
    - Recompute SOI and Hill spheres.
    - Re-skin PQS and materials.
    - Reset orbit renderers.
    - If more than one star contributes flux, decide whether to add a Harmony patch on `FlightIntegrator.CalculateSunBodyFlux`.
11. **Binary roots:** default to the primary-root S-type layout. Offer the Kopernicus-style hidden barycenter body for near-equal-mass pairs.
12. **Principia:** stricter spacing (Δ ≥ 12, low e) and documented as unsupported with runtime re-skinning until tested.

---

## 13. Open questions

1. Eker 2018 coefficients and Kopparapu Table 3 coefficients, which need direct extraction.
2. Stock recompute behaviour after runtime field edits (`hillSphere`, `sphereOfInfluence`, `GeeASL`, `resetTimeWarpLimits()`, `CBUpdate()`).
3. Stock values for Kerbol GM, Kerbin SMA and SOI, atmosphere depths and `inverseRotThresholdAltitude`. Dump them in-game.
4. The display-name mechanism, given that `displayName` is get-only: which patch point covers every UI path?
5. Stock semantics of `solarRotationPeriod` (bool) and `solarDayLength`.
6. Whether cross-OS libm divergence actually occurs under KSP's Mono 2019.4. Test with large hashed `Math.Pow`/`Exp`/`Log` runs on both platforms.
7. Galaxy size: a real 15 kpc disc with `interstellarScale`, or a compressed toy galaxy.
8. The PQS radius ceiling for jitter-free terrain.
9. Science and contract keying for pool bodies.
10. Remnant roots (WD, NS, BH): visual-only radius plus a minimum-periapsis clamp.
11. Runtime PQS and scaled-space rebuild cost for re-skinning (section 9.6).
12. Krakensbane `MaxV` and FrameVel semantics.
13. Principia behaviour when bodies change at runtime.

---

## Source index

**KSP API and source code**
- https://kspmoddinglibs.github.io/KSPDocsSite/class_celestial_body.html
- https://kspmoddinglibs.github.io/KSPDocsSite/class_floating_origin.html
- https://kspmoddinglibs.github.io/KSPDocsSite/class_time_warp.html
- https://kspmoddinglibs.github.io/KSPDocsSite/class_krakensbane.html
- https://www.kerbalspaceprogram.com/ksp/api/class_krakensbane.html
- https://kspmoddinglibs.github.io/KSPDocsSite/class_celestial_body_science_params.html
- https://www.kerbalspaceprogram.com/ksp/api/class_celestial_body_science_params.html
- Kopernicus (`/tmp/claude-0/research-clones/Kopernicus`):
  - `src/Kopernicus/Injector.cs`
  - `src/Kopernicus/Utility.cs`
  - `src/Kopernicus/RuntimeUtility/RuntimeUtility.cs`
  - `src/Kopernicus/RuntimeUtility/DiscoverableObjects.cs`
  - `src/Kopernicus/Configuration/PropertiesLoader.cs`
  - `src/Kopernicus/Configuration/Body.cs`
  - `src/Kopernicus/Configuration/PQSLoader.cs`
  - `src/Kopernicus/Components/LightShifter.cs`
  - `src/Kopernicus/Components/KopernicusStar.cs`
  - `src/Kopernicus/Components/KopernicusSolarPanel.cs`
  - `src/Kopernicus/Components/Ring.cs`
  - `src/Kopernicus/Components/MaterialWrapper/*`
- Kopernicus wiki: https://kopernicuswiki.github.io/main/Properties.html
- Sigma Dimensions README: `/tmp/claude-0/research-clones/SigmaDimensions/README.md`
- Unity: https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Mathf.CorrelatedColorTemperatureToRGB.html, https://docs.unity3d.com/ScriptReference/Mathf.CorrelatedColorTemperatureToRGB.html

**KSP developer posts and mod threads**
- https://kerbalspaceprogram.com/news/dev-diaries-developer-insights-10-collisions
- https://www.kerbalspaceprogram.com:443/news/dev-diaries-developer-insights-12-planet-tech
- Principia: https://forum.kerbalspaceprogram.com/topic/162200-wip181-191-1101-1110%E2%80%932-1122%E2%80%935-principia%E2%80%94releases-every-new-moon%E2%80%94n-body-and-extended-body-gravitation

**Papers: galaxy and stellar populations**
- Kroupa 2001: https://arxiv.org/abs/astro-ph/0102155
- Chabrier 2003: https://arxiv.org/abs/astro-ph/0304382
- https://pimf.readthedocs.io/en/latest/_sources/functional_forms/chabrier.md
- IMF package: https://arxiv.org/pdf/2607.26007
- Eker 2018: https://arxiv.org/abs/1807.02568
- Bland-Hawthorn & Gerhard 2016: https://arxiv.org/abs/1602.07702, https://arxiv.org/pdf/2108.10413
- Ringermacher & Mead 2009: https://arxiv.org/abs/0908.0892
- Raghavan 2010: https://chara.gsu.edu/files/papers/2010_Raghavan_ApJ_190_1.pdf
- Duchêne & Kraus: https://arxiv.org/pdf/1403.1907

**Papers: planets**
- https://arxiv.org/pdf/1907.07773
- https://arxiv.org/pdf/1309.6861
- Chen & Kipping 2017: https://arxiv.org/abs/1603.08614
- https://arxiv.org/pdf/2311.12593
- Bovaird & Lineweaver 2013: https://arxiv.org/abs/1304.3341, https://arxiv.org/pdf/1405.2259
- Occurrence:
  - Fressin 2013: https://www.arxiv.org/abs/1301.0842
  - Petigura, Marcy & Howard 2013: https://www.arxiv.org/pdf/1304.0460
  - Petigura 2013 PNAS: https://pmc.ncbi.nlm.nih.gov/articles/PMC3845182
  - https://arxiv.org/pdf/1802.09526
  - https://arxiv.org/pdf/1406.6048
- Fischer & Valenti (via): https://arxiv.org/pdf/1605.04310, https://arxiv.org/pdf/1911.05830
- Kopparapu: https://arxiv.org/pdf/2301.13836, https://pmc.ncbi.nlm.nih.gov/articles/PMC4156685, https://arxiv.org/pdf/1608.06772
- Zahnle & Catling 2017: https://arxiv.org/abs/1702.03386
- 3D cosmic shoreline: https://arxiv.org/html/2507.02136
- Snow line: https://arxiv.org/pdf/astro-ph/9911390, https://en.wikipedia.org/wiki/Frost_line_(astrophysics)

**Star colour**
- https://jila.colorado.edu/%7Eajsh/colour/Tspectrum.html
- https://tannerhelland.com/2012/09/18/convert-temperature-rgb-algorithm-code.html
- https://ui.adsabs.harvard.edu/abs/2021AN....342..578H/abstract
- https://ui.adsabs.harvard.edu/abs/2021RNAAS...5..201C

**Procedural generation practice**
- https://beltoforion.de/en/spiral_galaxy_renderer
- https://arxiv.org/pdf/physics/0702137
- Elite / Stellar Forge:
  - https://80.lv/articles/generating-the-universe-in-elite-dangerous/
  - https://forums.frontier.co.uk/threads/discovery-scanner-1-creating-a-galaxy-with-dr-anthony-ross.389620/page-2
  - https://forums.frontier.co.uk/goto/post?id=8727365
  - https://forums.frontier.co.uk/threads/rv-sonnenkreis-decoding-universal-cartographics.196297/page-18
  - https://forums.frontier.co.uk/threads/theory-stellarforge-tracks-stars-through-their-entire-lifecycle.621311
- BBC Elite: https://elite.bbcelite.com/deep_dives/generating_system_data.html, https://elite.bbcelite.com/deep_dives/galaxy_and_system_seeds.html
- SpaceEngine: https://medium.com/inner-worlds/inner-worlds-i-vladimir-romanyuk-the-space-engineer-276fccfc36dc, https://en.wikipedia.org/wiki/SpaceEngine
- Squirrel noise ports: https://gist.github.com/kevinmoran/0198d8e9de0da7057abe8b8b34d50f86, https://www.npmjs.com/package/squirrel-noise-5, https://docs.rs/crate/squirrel-rng/0.4.0/source/src/lib.rs
- SplitMix64 reference (not fetched): https://prng.di.unimi.it/splitmix64.c
