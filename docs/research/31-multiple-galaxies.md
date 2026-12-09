# Research: multiple galaxies at real scale in one save

Written for the owner's question of 2026-12-09: is it too soon to start on a real-scale universe with several galaxies?
The answer given was "too soon to build, the right time to plan". This report is the research behind
`docs/multi-galaxy-plan.md`.

Sources:
- the repo on `main` (982bd57), cited `File.cs:line` under `src/ProceduralGalaxies.Core/` or `src/ProceduralGalaxies/`;
- research 10, 19, 26, 28, 29 and 30, `docs/flying-plan.md`, `docs/deep-sky-plan.md`, `docs/surface-features-plan.md`;
- papers and agency pages for the astronomy, with URLs in each section and under "Sources";
- the Local Volume Database (LVDB; Pace 2024), the maintained successor of McConnachie's 2012 catalogue. Its CSV is
  kept with the script that counted from it (`lvdb_check.py`) in the workspace's
  `test-output/multi-galaxy-2026-12-09/lvdb/`, outside the repo;
- my own arithmetic, marked "derived", in the same folder's `mg_numbers.py` and `mg_galaxies.py`, with their output.

Read-only research. Nothing was built or run in game. UNVERIFIED marks what neither code, a source nor a test confirms.

## Summary

### Findings
1. **The identity model is already multi-galaxy.** A VBID carries a 64-bit seed (`Core/Model/Vbid.cs:20`), and a
   sector's hash starts from `SplitMix64.Mix(seed ^ GeneratorVersion.Current)` (`Core/Generation/SectorGenerator.cs:122`).
   So a second seed is a second, independent galaxy from the same code, and every saved reference (parked systems,
   favourites, gap records, progress, the travel destination) already names its galaxy. Six places refuse other seeds
   today (§4.3). Other galaxies' seeds can be derived from the save's seed without changing the VBID grammar (§4.1).
   One trap: the home check `HomeSystem.IsHome` ignores the seed (`Core/Sky/HomeSystem.cs:24`), and its 49 calls in 23
   files rely on a seed check made before them; it must become seed-aware before other seeds are accepted (§4.3).
2. **Precision is not the problem; the root already solved it.** Stars sit about a root that follows the player
   (flying plan FD16–FD18), tested to 8.2e20 m (flying step 2). Intergalactic distances only push bodies nobody is near
   further out: the double step is 262 km at the nearest cloud (1.5e21 m), 4,200 km at a 2.5 Mly neighbour
   (2.4e22 m) and 134,000 km at 1e24 m. Stock's float distance code already overflows at 1.8e19 m, inside the home
   galaxy, so nothing new of that kind appears. Offsets between galaxies must be computed galaxy-local first (§5).
   One thing is new and unmeasured: Kerbol 1.5e21–5e22 m from the root (probe M0.1).
3. **Time is the problem.** The nearest cloud is 160,000 ly away: 5,300 years at Blueshift's 30 c (1.7e11 s, 19 real
   days at 100,000× warp). A 2.5 Mly neighbour is 83,000 years at 30 c (2.6e12 s), past the 1e12 s UT limit; at 1 c
   its light time is 7.9e13 s, where KSP's clock runs 17–56 % wrong (research 26). UT is a budget the whole save shares:
   six 30 c trips to the cloud spend it all. Between galaxies, travel needs wormholes or a Jump whose time cost is a
   gameplay value (§8).
4. **The home galaxy can stay byte-identical.** Only `ExpectedStarCountQ16` (`SectorGenerator.cs:30-61`) depends on the
   galaxy's shape; the per-star path (`:64-116`) does not. Populations are two lines of `SystemGenerator.cs` (`:40-41`)
   whose draws can be remapped for other galaxies without adding draws (with their copy in `StarEstimate`, which the map
   and sky use; §3.4). New shapes can follow the spiral arms'
   precedent: `DetMath`, then quantised to Q16 before touching the integer count (`SectorGenerator.cs:57-59`). The golden
   file proves home unchanged at every commit (§3.6, §3.7).
5. **The real neighbourhood is mostly dwarfs.** Within the Local Group's zero-velocity radius (about 1.06 Mpc) the
   LVDB lists 127 dwarfs, 111 of them confirmed galaxies; only three members are spirals (Milky Way, M31, M33) and one
   a Magellanic irregular (LMC). The Milky Way has 57 confirmed satellites (14 brighter than M_V −8); M31 has 39 known.
   Among bright galaxies, though, a third are ellipticals and lenticulars, which the Local Group nearly lacks (§1, §3.1).
6. **Dense galaxies break two assumptions.** A compact elliptical like M32 holds about 4.7 stars per cubic light-year
   inside its half-light radius (derived): 1.2 million per 64 ly sector, six times `MaxStarsPerSector`, and 3e8 stars
   inside the sky's 256 ly resolve radius. Sector size must be set per galaxy, a core density cap is needed for
   gameplay, and the sky must budget its resolve radius by star count (§3.6, §6.3).
7. **Black holes scale cleanly.** With the mapper's rules a black hole's surface speed is 0.11 c at any mass, and an SOI
   of 5e13 m × √(M / 4.15e6 M☉) keeps the centre's gentle 2 mm/s² edge: 3e14 m for an M31-like 1.5e8 M☉ (Kormendy & Ho
   on a 3.6e10 M☉ bulge). M33 has none (under 1,500 M☉). Above about 1e9 M☉ a black hole's KSP radius (1.1e12 m) and SOI
   start to crowd the 1e13 m ring the anchor sits on; above about 9e9 M☉ the body would reach the root (§3.5).
8. **The sky is the payoff, and cheap.** From the home galaxy the clouds are V 0.1 and 2.3 and a 2.5 Mly spiral V 3.4,
   all extended and near the dark-sky surface brightness (about 22 mag/arcsec²). From a cloud the home galaxy spans about
   34° at about V −3 (derived). The CPU reference of the volumetric map (`GalaxyVolumeRenderer.Trace`) already gives
   linear light along any ray from any point, so external galaxies can be baked into the far tier with little new code;
   each covers a small part of the sky except the host seen from its satellite (§6).
9. **The map needs a level, not a rewrite.** The camera stops at 200,000 ly (`Core/Map/GalaxyMapCamera.cs:35`). A
   universe level above it, per-galaxy volume draws (the shader already takes the eye in galaxy coordinates) and
   impostors for small galaxies cover it (§6.4, §7).
10. **No new KSP bodies, no pool change.** The universe is Core data. Saves gain two keys; old saves migrate by gaining
    the neighbours, nothing else (§4.3).

### Recommendation
- **Scope:** a staged path to a Local Group. Stage A, the home galaxy's satellites (a Magellanic-like pair and dwarf
  spheroidals within about 1e6 ly); stage B, the rest of a Local Group (a 2.5 Mly spiral neighbour, a small spiral,
  compact and dwarf ellipticals, isolated dwarfs). A Local Volume of nearby groups (stage C) only if wanted later; no
  endless universe (§2).
- **Identity:** the save's seed is the universe seed and home's galaxy seed; other galaxies' seeds are derived from it;
  VBIDs keep their grammar; a galaxy's ID is its seed (§4).
- **Generation:** one model interface per galaxy type, home's disc path untouched, populations by remapped draws,
  black holes by the bulge relation, frozen once shipped under a new `Universe.Version` (§3).
- **Travel:** wormholes between galaxies when the flying plan builds them; Jump across galaxies in the meantime; every
  intergalactic time cost a gameplay duration (§8).
- **When:** after the flying plan's steps 4–6. The offline Core work (catalogue, models) can run beside the surface
  features waves; their files barely touch (§11).

---

## 1. The real neighbourhood

### 1.1 Local Group members
Distances from the Sun (D) and from the host's centre (D_host), absolute V magnitude, stellar mass, half-light radius
(circularized: the catalogue's major-axis value × √(1 − ellipticity)) and mean spectroscopic [Fe/H]. From the LVDB CSV
unless noted (https://github.com/apace7/local_volume_database, Pace 2024,
https://arxiv.org/abs/2411.07424).

| Galaxy | Type | D (kpc) | D_host (kpc) | M_V | log M*/M☉ | r_h (pc) | [Fe/H] |
|---|---|---|---|---|---|---|---|
| LMC | barred Magellanic irregular | 49.6 (1) | 49.1 (MW) | −18.1 | 9.46 | 2,544 | about −0.5 to −0.7 (2) |
| SMC | irregular | 62.1 (62.4 in (3)) | 22.8 (LMC, its catalogue host); 59.6 from the MW's centre | −16.8 | 8.94 | 1,070 | about −1 (2) |
| Sagittarius dSph | disrupting dwarf spheroidal | 26.3 | 18.6 (MW) | −13.5 | 7.63 | 1,566 | −0.53 |
| Fornax | dSph | 143 | 145 | −13.4 | 7.59 | 695 | −1.07 |
| Sculptor | dSph | 84 | 84 | −10.8 | 6.54 | 223 | −1.73 |
| Draco | dSph | 82 | 82 | −8.9 | 5.78 | 220 | −2.2 |
| Ursa Minor | dSph | 70 | 72 | −8.9 | 5.78 | 250 | −2.23 |
| Carina | dSph | 104 | 105 | −9.4 | 5.99 | 244 | −1.8 |
| Sextans | dSph | 86 | 89 | −8.7 | 5.72 | 486 | −1.97 |
| Leo I | dSph | 258 | 262 | −11.8 | 6.96 | 229 | −1.58 |
| M31 | spiral, SA(s)b | 761 (4) | — | about −21 | about 11.0–11.2 (5) | disc h_R 5.3 kpc (6) | — |
| M33 | spiral, SA(s)cd | 840 (7) | about 230 (M31) | about −19 | 9.69 (8) | inner h_R 1.2–1.6 kpc (9) | — |
| M32 | compact elliptical | 773 | 6.5 (M31) | −16.3 | 8.77 | 91 | — |
| NGC 205 | dwarf elliptical | 836 | 60 (M31) | −16.5 | 8.84 | 451 | — |
| NGC 147, NGC 185 | dwarf ellipticals | 735, 649 | 106, 155 (M31) | −16.6, −15.6 | 8.86, 8.47 | 1,051, 490 | — |
| IC 10 | starburst dwarf irregular | 769 | 247 (M31) | −14.9 | 8.21 | 534 | — |
| NGC 6822 | dwarf irregular, isolated | 570 | 563 (MW) | −15.7 | 8.51 | 1,673 | −1.05 |

(1) Pietrzyński et al. 2019, https://arxiv.org/abs/1903.08096. (2) From the Kirby relation (§3.4) and the general
literature; the LVDB has no single value; UNVERIFIED as a catalogue number. (3) Graczyk et al. 2020,
https://ui.adsabs.harvard.edu/abs/2020arXiv201008754G/abstract. (4) Li et al. 2021, μ = 24.407,
https://arxiv.org/abs/2107.08029. (5) 1.0–1.5e11 M☉, 56 % in the disc: Tamm et al. 2012,
https://arxiv.org/abs/1208.5712. (6) Courteau et al. 2011, bulge Sérsic n 2.2, R_e 1.0 kpc,
https://arxiv.org/abs/1106.3564. (7) Breuval et al. 2023, https://arxiv.org/abs/2304.00037. (8) 4.9 ± 0.6e9 M☉,
Corbelli et al. 2014, https://arxiv.org/abs/1409.2665. (9) Secondary citations in https://arxiv.org/abs/1106.4704.

**The two big spirals' frames.**
- **Milky Way** (Bland-Hawthorn & Gerhard 2016, https://arxiv.org/abs/1602.07702): stellar mass 5 ± 1e10 M☉, of which
  the bulge and bar 1.4–1.7e10 (about 0.3); thin disc 3.5e10 M☉, scale length 2.6 ± 0.5 kpc, height 300 pc; thick disc
  6e9 M☉, 2.0 kpc and 900 pc; virial mass 1.3e12 M☉ within 282 kpc; star formation 1.65 M☉/yr; R0 = 8.2 kpc.
  The generator's home galaxy uses 8,500 ly (2.6 kpc) and 1,000 ly (307 pc) (`GalaxyParameters.cs:36-37`), and holds
  8.7e10 stars at 100 % density (derived; research 19 §1).
- **M31:** disc scale length 5.3 ± 0.5 kpc, about twice the Milky Way's; a classical-looking bulge with n 2.2 and
  R_e 1.0 kpc; dark halo 0.8–1.1e12 M☉; star formation about 0.2–0.6 M☉/yr
  (https://science.nasa.gov/missions/hubble/nasas-hubble-shows-star-formation-in-andromeda-galaxy-winding-down/,
  https://arxiv.org/abs/astro-ph/0306149).
- **LMC:** total mass 1.4e11 M☉ (Erkal et al. 2019, https://arxiv.org/abs/1812.08192), disc scale length 1.3–1.5 kpc
  (van der Marel 2001, https://arxiv.org/abs/astro-ph/0105340), an off-centre bar; star formation about 0.2 M☉/yr
  (Harris & Zaritsky 2009, https://arxiv.org/abs/0908.1422).
- **SMC:** stellar mass sources disagree (2.5e8 to 1.8e9 M☉, https://arxiv.org/abs/astro-ph/0312462); about 7 kpc
  deep along the line of sight (Graczyk 2020).

### 1.2 How many members
- **McConnachie 2012:** 73 of 100 galaxies (besides the Milky Way and M31) are definite or likely members; the group's
  zero-velocity radius is 1,060 ± 70 kpc (https://arxiv.org/abs/1204.1562). Karachentsev 2005 gives 0.94 ± 0.10 Mpc and
  a group mass of 1.2e12 M☉ (https://arxiv.org/abs/astro-ph/0410065).
- **LVDB today** (counted, `lvdb_check.txt`): 127 dwarfs within 1,060 kpc of the group's barycentre, 111 confirmed
  galaxies. The Milky Way's system (host the Milky Way or the LMC): 71 objects, 57 confirmed galaxies; of those, 14 are
  brighter than M_V −8, 35 than −4. M31: 39 satellites.
- **Predicted:** 220 ± 50 Milky Way satellites brighter than M_V 0 with r_h > 10 pc within the virial radius, about 150
  still undiscovered; about 6 ± 2 came in with the LMC (Nadler et al. 2020, https://arxiv.org/abs/1912.03303).
- **Other hosts like ours:** the SAGA survey found 378 satellites of 1e6–1e10 M☉ around 101 Milky-Way-mass hosts, a
  mean of 3.7 per host, from 0 to 13 (https://arxiv.org/abs/2404.14498). By that measure the Milky Way's (LMC, SMC,
  Sagittarius, Fornax) is a rich system.
- **Gas against distance:** of the 110 Local Group dwarfs within 300 kpc of the Milky Way or M31, six hold detected HI
  (LMC, SMC, IC 10, LGS 3, NGC 185, NGC 205; counted). Dwarf spheroidals sit close to their hosts and are gas-free;
  dwarf irregulars live farther out (https://arxiv.org/abs/1410.0028); satellites stay gas-rich above about 1e7 L☉
  (https://arxiv.org/abs/2206.11907).

### 1.3 Beyond the group
| Group | Distance (Mpc) | Zero-velocity radius (Mpc) | Members | Note |
|---|---|---|---|---|
| Maffei | about 3.0 | — | — | behind the Milky Way's plane |
| IC 342 | 3.28 | — | — | |
| M81 | 3.63 | 1.05 | 29 | |
| Centaurus A | 3.66 | 1.26 (with M83) | 28 | the nearest giant elliptical |
| Sculptor (NGC 253) | 3.94 | 0.70 | — | |
| M83 | 4.56 | — | 14 | |
| Virgo cluster | about 16.5 | depth 2.4 ± 0.4 | over 1,000 | (Mei et al. 2007, https://arxiv.org/abs/astro-ph/0702510) |

Group values from Karachentsev 2005 (above). So the nearest giant ellipticals and lenticulars are 3–4 Mpc (10–13 Mly)
away, four to five times the distance to M31.

**Galaxy density** (Baldry et al. 2012 stellar mass function, double Schechter with log M* = 10.66, φ1 = 3.96e-3,
α1 = −0.35, φ2 = 0.79e-3 Mpc⁻³, α2 = −1.47; https://arxiv.org/abs/1111.5707; integrals derived by the research agent):

| Stellar mass above | Number per Mpc³ | Mean spacing (Mpc) |
|---|---|---|
| 1e8 M☉ | 0.033 | 3.1 |
| 1e9 M☉ | 0.012 | 4.3 |
| 1e10 M☉ | 4.7e-3 | 6.0 |
| 1e11 M☉ | 3.2e-4 | 14.6 |

Extrapolated to 1e6 M☉ the density is about 0.26 per Mpc³. Real galaxies cluster: the Milky Way and M31 are 0.76 Mpc
apart, the next groups 3–4 Mpc away. The Local Volume's light density is 2.2 times the cosmic mean (Karachentsev et
al. 2013, UNGC, https://arxiv.org/abs/1303.5328). An endless universe at these densities holds about 1.4e5 galaxies above
1e8 M☉ within 100 Mpc, and 1.4e8 within 1 Gpc (derived).

### 1.4 What a template would hold
Derived from §1.1–1.2, for the plan's MG5. Ranges are what a seeded member draws within. Star counts use the home
generator's ratio of 1.74 stars per solar mass of real stellar mass (8.7e10 generated stars for the Milky Way's 5e10 M☉;
derived, `mg_galaxies.txt`).

| Role | Stage | From its host's centre | Stellar mass (M☉) | Stars at 100 % (derived) | Model |
|---|---|---|---|---|---|
| Home | — | — | (5e10) | 8.7e10 | home disc, unchanged |
| Large cloud | A | 45–55 kpc (147,000–180,000 ly) | 2–4e9 | about 5e9 | irregular disc with an off-centre bar |
| Small cloud | A | 55–65 kpc, within 25 kpc of the large cloud | 3e8–1.5e9 | about 1.5e9 | clumpy irregular |
| Home's dwarf spheroidals | A | 60–260 kpc (beyond 1.2 × the disc radius) | 1e5–5e7 (classical), 1e3–1e5 (ultra-faint) | 2e3 to 9e7 | spheroid |
| Large spiral | B | 700–830 kpc from home's centre | 1–1.5e11 | about 2e11 | disc, classical bulge, two main arms |
| Its compact elliptical | B | 25–40 kpc (beyond the spiral's disc; real M32: 6.5) | 5e8–1e9 | about 1e9 | spheroid, dense |
| Its dwarf ellipticals | B | 50–160 kpc | 3e8–8e8 | about 1e9 | spheroid |
| Its dwarf spheroidals | B | 50–300 kpc | as home's | as home's | spheroid |
| Small spiral | B | 180–260 kpc from the large spiral | 3–7e9 | about 8.5e9 | bulgeless flocculent disc |
| Isolated dwarf irregulars | B | 300–1,000 kpc from either large host | 1e6–3e8 | up to 5e8 | clumpy irregular |

**No overlaps.** Real satellites can sit inside their host's extent (M32 is 6.5 kpc from M31's centre, inside its disc;
Sagittarius is inside the Milky Way's). A template can instead keep every member's extent (the radius beyond which its
model gives no stars) clear of every other's, with a margin. Then any place belongs to at most one member, and star
queries, the approach guard and FD20's SOI check stay single-galaxy. Stage B's compact elliptical then sits beyond the
large spiral's disc radius (about 25–40 kpc, not M32's 6.5). Overlapping members are possible later; they need merged
star queries across members.

## 2. Scope options

### 2.1 The three options in numbers
| | (a) Home and its satellites | (b) A Local Group | (c) An endless universe |
|---|---|---|---|
| Radius | about 1e6 ly (300 kpc) | about 5e6 ly (1.5 Mpc) | unbounded; 1e9 ly and more |
| Galaxies | 2 clouds, 10–60 dwarfs | 50–120 (§1.2) | 1e5 within 100 Mpc above 1e8 M☉ (§1.3) |
| Types | irregulars, dwarf spheroidals | plus two spirals, a compact and dwarf ellipticals, dwarf irregulars | every type, giant ellipticals and lenticulars included |
| Farthest double step about the root | 524 km (1e6 ly) | 8,400 km (5e6 ly) | 1.7e10 m at 1e26 m (§5.2) |
| Nearest other galaxy at 30 c | 5,300 years (cloud) | the same; 83,000 years to the big spiral, past the UT limit | the same; the next group (12 Mly) 400,000 years |
| Map | a universe level to about 2e6 ly | to 2e7 ly | to 1e10 ly; galaxies as clouds of points, like stars today |
| Catalogue | finite, fixed roles | finite, fixed roles | cells of space, generated on demand; a save registry to resolve seeds (§4.5) |
| New sky | the clouds from home; home from a cloud or a dwarf | plus the big spiral's 3° spindle; home as a 2° spiral from it | plus a background of faint galaxies |

### 2.2 How others do it (behaviour only)
- **SpaceEngine** shows over ten thousand catalogued galaxies, plus procedural ones that "exceed the observable universe"
  (https://spaceengine.org/manual/faq/). Its 2012 design addressed procedural galaxies by universe sector, node and
  index, first spread uniformly in a cube about 10 Gpc across, with clusters and filaments planned
  (https://spaceengine.org/news/blog120306). A 2025 update tuned type probabilities and the elliptical radius–luminosity
  relation, and keeps procedural galaxies away from the Milky Way (https://spaceengine.org/news/blog251118). Travel is a
  free camera with adjustable speed, a go-to command, and ships with warp drives (https://spaceengine.org/): it never
  has to keep a physics simulation precise or a clock sane, which a KSP save must.
- **Elite Dangerous** has one Milky Way at 1:1 with about 400 billion systems
  (https://www.elitedangerous.com/explore). Andromeda and the Magellanic Clouds are only in the skybox; there is no
  intergalactic travel (player forums, https://forums.frontier.co.uk/goto/post?id=3137765; no official statement
  found).

### 2.3 Recommendation
A staged path that ends at (b):
- **(a) first** gives the views that most change the game (the home galaxy seen from outside, §6.1) for the smallest
  generator work: two model families (irregular and spheroid), no giant black holes, no ellipticals.
- **(b) next** adds the big spiral, its 1e8 M☉ black hole, the ellipticals and a second spiral. Its catalogue is still
  finite and hand-shaped, and every member is reachable by wormhole or Jump.
- **(c) is not worth it here.** Every galaxy beyond the Local Group is out of reach within the clock's limit except by
  wormhole, so (c) is mostly a map and sky feature. It also needs a save registry to resolve galaxy seeds (§4.5) and a
  map tier for millions of galaxies. A finite Local Volume (the nearest groups, with a giant elliptical and lenticulars,
  to about 3e7 ly) is the useful part of (c), and a later plan can add it as stage C without changing (a) or (b).
- The catalogue for (a) and (b) can be generated whole from the start (every role, in fixed order), so (b) adds galaxy
  models, never catalogue changes, and no save made under (a) sees its galaxies move.

## 3. Generating galaxies

### 3.1 Types and their shares
**Bright galaxies** (Nair & Abraham 2010, 14,034 SDSS galaxies brighter than g = 16; https://arxiv.org/abs/1001.2401):

| E | E/S0 | S0 | S0/a | Sa–Sab | Sb–Sbc | Sc–Scd | Sd–Sm | Im | unclassified |
|---|---|---|---|---|---|---|---|---|---|
| 19.4 % | 7.5 % | 6.9 % | 8.5 % | 15.8 % | 22.1 % | 15.0 % | 1.7 % | 0.2 % | 2.5 % |

- **Bars:** 26 % of that sample, 34–42 % in Sb and Sd; Galaxy Zoo 2 finds 29.4 ± 0.5 % of 13,665 discs, more in red,
  bulge-heavy discs (Masters et al. 2011, https://core.ac.uk/download/29578459.pdf). In the near infrared 56 % are
  strongly barred and 16 % weakly (72 %), against about 30 % strongly barred in optical catalogues (Eskridge et al.
  2000, https://arxiv.org/abs/astro-ph/9910479).
- **Arm classes:** grand design 13 % (Elmegreen & Elmegreen 1987); 50 % flocculent, 32 % multi-arm, 18 % grand design in
  the S4G infrared sample (Buta et al. 2015, https://arxiv.org/abs/1501.00454); 38 / 59 / 3 % in an SDSS sample of 2024
  (https://arxiv.org/abs/2410.07676). The often quoted 30 / 60 / 10 is a rough summary.
- **By number,** dwarfs dominate: about three quarters of the 869 galaxies within 11 Mpc are dwarfs, in a catalogue only
  40–60 % complete (UNGC, above). In the Local Group, 3 of about 114 galaxies are spirals.
- **Environment** (Dressler 1980, as summarised in https://arxiv.org/abs/astro-ph/9708058): the emptiest regions hold
  about 80 % spirals, 10 % S0 and 10 % ellipticals; the densest cluster cores about 10 %, 40 % and 50 %. A group like
  ours is spiral- and dwarf-rich, with no giant elliptical.

### 3.2 Structure by type
| Type | Light profile | Bulge share B/T (K band) | Disc scale length | Thickness or shape | Arms and bars |
|---|---|---|---|---|---|
| Sa | disc n = 1, bulge n ≈ 2.6 | 0.31 | 2.6 kpc | h_R / h_z ≈ 7 | pitch about 5° (Kennicutt) |
| Sb (M31-like) | bulge n ≈ 2.0 | 0.20 | 3.3 kpc (M31: 5.3) | as above | pitch about 12° |
| Sc | bulge n ≈ 1.8 | 0.08 | 3.2 kpc | as above | pitch about 15° |
| Scd (M33-like) | bulge n ≈ 1.2 or none | 0.06 | 3.1 kpc (M33: 1.2–1.6) | as above | flocculent, pitch 20–30° |
| Sm, Magellanic irregular | bulge n ≈ 0.4 | 0.03 | 3.9 kpc (LMC: 1.4) | thick | an off-centre bar, one arm |
| Elliptical | Sérsic n about 4 (2 to 10, rising with luminosity; UNVERIFIED spread) | 1 | — | E0–E7: axis ratio 1 to 0.3; mostly oblate | none |
| Dwarf elliptical | n 1.7–1.8 (NGC 147, 185) | — | — | flattened, ellipticity about 0.4 | none |
| Dwarf spheroidal | n median 0.76 (0.59–0.95) | — | — | ellipticity 0.2–0.4 | none |
| Dwarf irregular | near-exponential, clumpy | — | 0.4–1.7 kpc (r_h) | thick, lumpy | star-forming knots |

Sources: B/T, bulge n and disc scale length are Graham & Worley 2008 K-band medians (https://arxiv.org/abs/0805.3565);
h_R / h_z = 7.3 ± 2.2, with discs truncating at about 3.6 h_R (https://arxiv.org/abs/astro-ph/0109480); the En
classes (n = 10(1 − b/a), none flatter than E7; Thuan & Gott 1975, https://www.nature.com/articles/257774a0.pdf), mostly
oblate shapes with brighter ellipticals rounder (Padilla & Strauss 2008, https://arxiv.org/abs/0802.0877); pitch
angles Sa 4.6°, Sb 11.8°, Sbc 15.2°, Sc 15.5° (Kennicutt 1981, via https://arxiv.org/abs/astro-ph/0203220), with
about 7° of scatter and later types reaching 30° (https://arxiv.org/abs/1812.06010); dwarf Sérsic indices and
ellipticities from the LVDB (median of 149 dwarfs 0.76; counted).

**Sizes.** van der Wel et al. 2014 (https://arxiv.org/abs/1404.2844): R_eff / kpc = A (M* / 5e10 M☉)^α, with early types
log A = 0.60, α = 0.75 (scatter 0.10 dex) and late types log A = 0.86, α = 0.25 (0.16 dex). Shen et al. 2003 gives the
same at z ≈ 0 (https://arxiv.org/abs/astro-ph/0301527). So a member's size follows from its mass with a seeded scatter.

**Pitch and black hole** (Davis et al. 2017, https://arxiv.org/abs/1707.04001): log M_BH = 7.01 − 0.171 (|φ| − 15°),
scatter 0.43 dex. An M31-like 1.4e8 M☉ black hole goes with |φ| ≈ 8.4°, home's 4.15e6 M☉ with 17°, and a black
hole under 1e5 M☉ with 27° or more (derived). Using it ties a member's arms to its black hole. The home galaxy's fixed
12.5° (`GalaxyParameters.cs:43`) stays.

### 3.3 Density models beyond the disc
Home's model (`SectorGenerator.cs:30-61`, `Core/Sky/FarSkyModel.cs:11-22`) is `n = n0 · e^(−R/h_R) · e^(−|z|/h_z) ·
arms(x, y)`, evaluated at the sector's centre, zero beyond `MaxRadiusLy` and 16 scale heights. Its "bulge" is a region
name only (`RegionMap.cs:65-66`). The other types need:

- **Disc with a bulge and a bar** (spirals other than home): today's disc term plus a bulge term (a spheroid, below,
  with the type's B/T and n) plus an optional bar (a prolate spheroid of axis ratio about 0.3, along a seeded angle,
  inside the arms' start radius). Arms as today (`SpiralArms`), with the member's arm count, pitch and contrast;
  flocculent discs get many short, low-contrast arms, or arm contrast replaced by seeded noise patches.
- **Spheroid** (ellipticals, dwarf ellipticals, dwarf spheroidals; bulges): density a function of the ellipsoidal radius
  `m² = x²/a² + y²/b² + z²/c²`. A Sérsic profile has no closed-form 3D density; the usual approximation is Prugniel &
  Simien 1997's form, `ρ(m) ∝ (m/R_e)^(−p) · e^(−b_n (m/R_e)^(1/n))`, with `b_n ≈ 2n − 1/3 + 0.009876/n` and the fit
  `p ≈ 1 − 0.6097/n + 0.05463/n²` (Lima Neto et al. 1999). Both sets of coefficients are from memory, UNVERIFIED:
  check them against the papers (https://ui.adsabs.harvard.edu/abs/1997A%26A...321..111P) before step 2. Simpler stand-ins with exact 3D forms: Plummer
  `(1 + m²/a²)^(−5/2)` for dwarf spheroidals (projected index about 0.5–1) and Hernquist `1 / (m (m + a)³)` for
  ellipticals (close to n = 4 in projection). Model sheets (plan M0.4) choose between them.
- **Clumpy irregular:** an exponential disc or thick ellipsoid times a field of seeded Gaussian knots (star-forming
  regions) and a low-frequency noise; the large cloud adds an off-centre bar.

**Making them deterministic.** Each model is evaluated at the sector centre with `DetMath` (built from + − × ÷ and
`Math.Sqrt`, bit-identical on every runtime; `docs/determinism.md` rule 2), then quantised to Q16 before it multiplies
the integer central count, as `SpiralArms.DensityFactor` is today (`SectorGenerator.cs:57-59`). Any noise (an
irregular's knots) must be bit-exact too, built from `+ − ×`, `Math.Floor` and `Math.Sqrt` as `TerrainField` is
(`docs/determinism.md`, "Surfaces"); the sky's `GradientNoise3` is cosmetic code and is not held to that. Nothing in a
model may read `Math.Exp/Log/Pow`.

**Sampling.** Stars are spread uniformly inside a sector (`SectorGenerator.cs:105-116`), so a model is only as fine as
its sectors. 64 ly sectors are fine for discs (scale lengths of thousands of light-years) but coarse for an ultra-faint
dwarf with r_h about 100 ly and wrong for a compact elliptical (r_h about 300 ly with a steep cusp). Sector size is
already a parameter (`GalaxyParameters.cs:35`, 1–4,096 ly): set it per member.

### 3.4 Star populations by type
| Population | Ages | [Fe/H] | Source |
|---|---|---|---|
| Home thin disc (generator) | 0.1–10 Gyr | −0.06 dex/kpc around R0 = 8.2 kpc, σ 0.2 | `SystemGenerator.cs:40-41`, research 10 §3.4 |
| Home halo (generator) | 8–12 Gyr above 2,000 ly | as above | `SystemGenerator.cs:40` |
| Giant ellipticals, classical bulges | old (8–13 Gyr); field ellipticals about 2 Gyr younger than cluster ones | about 0 to +0.3, α-enhanced +0.1 to +0.3 (UNVERIFIED values; the trends are sourced) | Thomas et al. 2005, https://arxiv.org/abs/astro-ph/0410209 |
| Mass trend | low-mass galaxies young and metal-poor, massive ones old and metal-rich, changing fast between 3e9 and 3e10 M☉ | — | Gallazzi et al. 2005, https://arxiv.org/abs/astro-ph/0506539 |
| Dwarfs (dSph and dIrr alike) | dSph: mostly old; 80 % of stars formed before z = 2 below 1e5 M☉, 30 % above 1e7 M☉; histories decline with τ ≈ 5 Gyr. dIrr: an early decline, then a constant rate | ⟨[Fe/H]⟩ = −1.69 + 0.30 log(M*/1e6 M☉), rms 0.17, for 10^3.5–10^9 M☉ | Weisz et al. 2014, https://arxiv.org/abs/1404.7144; Kirby et al. 2013, https://arxiv.org/abs/1310.0814 |

The Kirby relation gives about −0.65 for the large cloud, −0.8 for the small cloud, −1.2 for a Fornax-like dwarf, −1.8
for a Draco-like one and −2.3 for an ultra-faint of 1e4 M☉ (derived). The catalogue's spectroscopic means are Fornax
−1.07, Sculptor −1.73, Draco −2.2 and Ursa Minor −2.23: the relation is a mean, and single galaxies sit up to about
0.45 dex from it, so a member's value is best drawn around it with a spread wider than the quoted 0.17 dex.

**What this does in the generator.** Metallicity already drives giant-planet occurrence
(`pGiant = 0.4 · 10^(2·[Fe/H])`, `SystemGenerator.cs:308`) and the binary fraction (`:48`), and age drives stellar
evolution through `StellarModel.Evolve` (main-sequence lifetime 10 · M^−2.5 Gyr, `Core/Astro/StellarModel.cs:28`). So:
- a dwarf spheroidal at 11–13 Gyr has no main-sequence star above about 0.92 M☉: red dwarfs, K dwarfs, red giants and
  white dwarfs; at [Fe/H] −2 its giant-planet chance hits the 0.02 floor;
- an irregular is young and metal-poor: blue stars, nebulae, few gas giants;
- an elliptical is old and metal-rich: red, giant-planet-rich, no young stars.

**How to change it without new draws.** `SystemGenerator.Generate` draws the age as one uniform (`d.Range`, a single
`Uniform()`, `Core/Determinism/Draw.cs:23`) and the metallicity as an Irwin–Hall normal (12 uniforms, `Draw.cs:39-46`).
For other galaxies those same draws can be mapped through the population's inverse age distribution and its own mean,
gradient and spread. The other galaxy's branch must consume exactly one uniform for the age and twelve for [Fe/H], in
that order, so nothing after them moves. Home's two lines stay as they are, taken when the galaxy is home. Research 30
§3.1 rule 1 forbids new draws there for the same reason.

**The second copy.** `StarEstimate.EvolvedFrom` (`Core/MapData/StarEstimate.cs:69-78`) repeats the first draws of
`SystemGenerator.Generate` (age, [Fe/H], giant radius and luminosity) so the map and sky can show each star as its system
will evolve it, without generating the system. Its callers are `DeepSkyGenerator` (remnant hosts),
`SectorPhotometry`, `VisibleStars` and `GalaxyMapMode`. The population hook must go into both places, or a dwarf
spheroidal's stars would show on the map and in the sky as the home disc's young population (blue A and B stars) and
then load as red giants and white dwarfs. A Core test can hold the two copies together: for every population, the
estimate's age and kind equal the generated system's for a sample of stars.

### 3.5 Central black holes
**Relations.**
- Kormendy & Ho 2013, classical bulges and ellipticals only (https://arxiv.org/abs/1304.7762):
  - eq. 10: `M_BH / 1e9 M☉ = 0.49 (M_bulge / 1e11 M☉)^1.16`, intrinsic scatter 0.29 dex (0.49 % of the bulge at 1e11);
  - eq. 3: `log(M_BH / 1e9) = −0.510 + 4.377 log(σ / 200 km/s)`, scatter 0.29 dex.
  - Pseudo-bulges and bulgeless discs do not follow these and hold smaller black holes.
- McConnell & Ma 2013: `log M_BH = 8.46 + 1.05 log(M_bulge / 1e11)`, `8.32 + 5.64 log(σ/200)`
  (https://arxiv.org/abs/1211.2816).

**Measured.**
| Galaxy | M_BH (M☉) | Source |
|---|---|---|
| Milky Way (Sgr A*) | 4.30e6 (GRAVITY 2022); the code uses GRAVITY 2019's 4.15e6 (`GalacticCentre.cs:28`) | https://www.aanda.org/articles/aa/abs/2022/01/aa42465-21/aa42465-21.html |
| M31 | 1.4e8 (1.1–2.3e8) | Bender et al. 2005, https://arxiv.org/abs/astro-ph/0509839 |
| M33 | none: under 1,500 | Gebhardt et al. 2001, https://arxiv.org/abs/astro-ph/0107135 |
| LMC | about 6e5 (10^5.8 +0.2/−0.4), indirect, from hypervelocity stars | Han et al. 2025, https://arxiv.org/abs/2502.00102 |
| SMC | none known | — |
| Dwarfs | occupation "relatively high" for 1e9–1e10 M☉ galaxies; M–σ holds down to about 1e5 M☉; about 50 % is model-dependent | https://arxiv.org/abs/1911.09678 |

From eq. 10 (derived): an M31-like bulge of 3.6e10 M☉ gives 1.5e8 M☉ (M31's measured 1.4e8); an M32-like galaxy
of 5.9e8 M☉ gives 1.3e6 M☉ (literature about 2.5e6, UNVERIFIED here); a giant elliptical of 3e11 M☉, 1.8e9 M☉.

**In KSP**, with the mapper's rules (GM / 113, radius from the horizon × 0.376; `Core/Ksp/ScaleProfile.cs:6-10`, the
deep-sky plan's "Central black hole"), derived in `mg_numbers.txt`:

| M_BH (M☉) | KSP radius | Surface speed | SOI for a 2 mm/s² edge |
|---|---|---|---|
| 1e5 | 1.1e8 m | 0.108 c | 7.8e12 m |
| 1.27e6 (M32-like) | 1.4e9 m | 0.108 c | 2.8e13 m |
| 4.15e6 (home) | 4.6e9 m | 0.108 c | 5.0e13 m (built, `GalacticCentre.cs:34`) |
| 1.5e8 (M31-like) | 1.7e11 m | 0.108 c | 3.0e14 m |
| 1e9 | 1.1e12 m | 0.108 c | 7.8e14 m |
| 6.5e9 | 7.2e12 m | 0.108 c | 2.0e15 m |

- The surface speed does not depend on mass, so no orbit outside any of them is faster than light.
- `SOI = 5e13 m · √(M / 4.15e6 M☉)` keeps the centre's C2 edge (2 mm/s²) at any mass. Real spacing allows it: 3e14 m
  is 0.03 ly, and the flying plan's FD20 refuses only overlapping SOIs.
- **The anchor's ring.** The anchor sits 1e13 m from the root (`Core/Flight/GalaxyLayout.cs:145`). The home centre's
  5e13 m SOI already contains the root when the root anchors on it, and step 8 of the deep-sky plan passed in game that
  way. A black hole above about 1e9 M☉ would also have a body radius (1.1e12 m and more) approaching the ring; above
  about 9e9 M☉ (radius 1e13 m) the root would lie inside the body itself. Stage B's largest is about 1.5e8 M☉; stage C would need a
  larger ring for such systems.
- **Light:** the home centre is lit by S2 (DS12). Other centres need a star too: a seeded S-star on an orbit scaled by
  the mass (inside 0.9 × the SOI, the mapper's companion rule), as `GalacticCentre.S2Orbit` builds S2's.
- **Identity:** `GalacticCentre.Id(seed)` and `IsCentre` (`GalacticCentre.cs:53-59`) use the star index and sector
  alone, so every galaxy's centre already has a distinct VBID; only the mass, SOI and companion need to come from the
  member instead of constants.

### 3.6 How `SectorGenerator` generalizes
- **Shape-dependent:** only `ExpectedStarCountQ16` (`SectorGenerator.cs:30-61`): the range check
  (`MaxRadiusLy / SectorSizeLy + 2`), the disc's radial and vertical exponentials from `FixedMath.ExpNegQ30`, and the
  arm factor in Q16. Its first lines reject far sectors before multiplying or squaring (`:31-32, 40-41`), so a sector index of 1e6 or more (a
  place between galaxies) is safe.
- **Shape-independent:** `StarCount` (±25 % jitter and stochastic rounding, `:64-79`), `GenerateStar` and `StarFields`
  (per-star hashes for position, IMF mass and system seed, `:90-116`), `SectorBase` (`:120-126`). These stay shared;
  a model supplies only the expected count.
- **Integer bounds:** the central count is limited to 4e6 stars per sector (`GalaxyParameters.cs:78-83`) and the
  actual count to `MaxStarsPerSector` 200,000 (`:41`). The products in `ExpectedStarCountQ16` are shown below 2^63 for
  those bounds (`SectorGenerator.cs:52-53`); a model must keep the same bounds.
- **Densities by member** (derived, mean inside r_h, `mg_galaxies.txt`):

  | Member | Stars at 100 % | Stars per ly³ | Nearest star (ly) | Per 64 ly sector | Per 16 ly sector |
  |---|---|---|---|---|---|
  | Home, centre plane (generator) | 8.7e10 (all) | 0.096 | 1.2 | 25,000 | 390 |
  | Large cloud | 5.0e9 | 1.0e-3 (disc centre about 0.019) | 5.5 | 275 | 4 |
  | Small cloud | 1.5e9 | 4.3e-3 | 3.4 | 1,100 | 17 |
  | M32-like | 1.0e9 | 4.7 | 0.33 | 1,230,000 | 19,000 |
  | NGC 205-like | 1.2e9 | 0.045 | 1.6 | 11,900 | 185 |
  | Fornax-like | 6.8e7 | 7.0e-4 | 6.3 | 180 | 3 |
  | Draco-like | 1.0e6 | 3.4e-4 | 7.9 | 90 | 1 |
  | Ultra-faint, 1e4 M☉, r_h 30 pc | 1.7e4 | 2.2e-3 | 4.3 | 580 | 9 |

  So most members are sparser than home's disc and fine at 64 ly (or larger sectors for the sparse ones, to keep the
  map's sector counts down). The compact elliptical is the exception: at its real density 64 ly sectors overflow six
  times over, and its cusp is steeper still. With 16 ly sectors and a core cap of 1 star per ly³ (nearest star
  about 0.55 ly, ten times home's centre), no sector holds more than 4,100 stars.
- **FD20 at the cap** (two SOIs of 4e12 m are 8.5e-4 ly): the chance that a star's nearest neighbour is closer than
  that is `4/3 π n r³` = 2.6e-9 at 1 star per ly³, so about 3 failing pairs in a 1e9-star core (derived). The flying
  plan's check refuses loading such a pair together, as it should.
- **Other users of the shape:** `StarQuery.TouchesGalaxy` (the extent check before a sector scan), `FarSkyModel` (the
  sky's continuous density), `RegionMap` (names by geometry), `DeepSkyGenerator` (globular clusters on a halo-like
  distribution, about 150 per galaxy, `Core/DeepSky/DeepSkyGenerator.cs:84`), `GalaxyImageBaker` and `GalaxyVolume`
  (the map). Each needs its per-type version; home's stays as is.

### 3.7 Keeping the home galaxy byte-identical
The rule given: the home galaxy's output must not change, `GeneratorVersion` is never bumped, and saves keep their
seed. What makes that hold:
- **Same seed, same parameters, same code path.** Home is member 0 with the save's own seed (§4.1) and today's
  `GalaxyParameters` defaults; the models branch only for other members. A model interface whose home implementation
  is today's integer code, not a rewrite of it, keeps the operation order (`docs/determinism.md` rule 2's warning
  about `DetMath` applies to every integer and float step here).
- **No new draw** in `SystemGenerator`, and no change to existing streams (`HashStream`, append-only,
  `Core/Determinism/HashStream.cs:7-16`). New randomness for the catalogue comes from a tagged base, as `RegionMap` uses
  "REGION" (`RegionMap.cs:15`) and the surface features plan uses "PLANST".
- **The golden file:** every existing section must stay byte-identical; new sections (the catalogue, sector counts
  and systems per type) are added below them. CI runs it under .NET 8, .NET Framework and Mono.
- **New output, new version.** A model that later changes needs its own version, kept per save, the way
  `SurfaceGenerator.Version` keeps old terrain generable under parked vessels (`docs/determinism.md`, "Surfaces";
  research 30 §3.5). A `Universe.Version` covering the catalogue and all non-home models does this without touching
  `GeneratorVersion`, which would regenerate home.

## 4. Identity and saves

### 4.1 A universe seed and galaxy seeds
Three ways to name a star in another galaxy:

| | A: derived seeds | B: a galaxy part in the VBID | C: galaxies as regions of one sector grid |
|---|---|---|---|
| Form | `G<seed_k>/S<x.y.z>/<i>`, `seed_k = AddressHash.Of(seed, UniverseStream, k)` | `G<seed>/X<k>/S<x.y.z>/<i>` | `G<seed>/S<huge x.y.z>/<i>` |
| VBID grammar | unchanged (`Vbid.cs:78-107`) | changed: old builds reject the new form | unchanged |
| Per-galaxy code | `SectorGenerator(seed_k, model_k)` as today | the generator needs the galaxy part | one generator must know every galaxy's shape at every sector |
| Existing refusals | already right: a foreign seed is "another galaxy" (§4.3) | must learn the new part | wrong: a foreign star looks like a home star |
| Resolving a VBID to its galaxy | a seed → member map built from the catalogue (finite) | direct | by position |
| Home's stars | unchanged | unchanged | unchanged, but home's sector hash space is shared with every other galaxy |

**A is the clear choice.** It changes nothing for home, keeps one canonical text per body, gives each galaxy an
independent hash space, and the code's "another galaxy" checks already mean the right thing. Its only cost is the seed →
member map, about 100 entries built in microseconds at load. Member 0 keeps the save's seed; a derived seed equal to
any other member's is drawn again (probability about 1e-17 per save at 100 members; tested anyway).

### 4.2 Galaxy IDs and names
- **A galaxy's ID** is `G<seed_k, 16 hex>`, exactly the first part of its VBIDs. It does not parse as a VBID (which needs
  three or four parts, `Vbid.cs:83`), so it needs a small `GalaxyId` type; the jump box can take it.
- **Names.** Home's galaxy has no name today; its core has a seeded name (`RegionMap.CoreName`), which the black hole
  already uses ("<core> A*", `GalacticCentre.cs:63-67`). Members can take seeded proper names from `Names.ProperName`
  on their own stream, with a type word ("Cloud", "Dwarf", "Galaxy").
- **Star catalogue names** are "PG <sector>-<index>" (`Core/Model/StarRecord.cs:40-41`) and the jump box parses that
  form back with the home seed (`Browse/JumpTarget.cs:67-77`). In another galaxy the same text would name a home star;
  a galaxy code is needed ("PG7 12.-3.0-42"). Display and search only.

### 4.3 What saves hold now, and what changes
`GalaxyScenario` (`src/ProceduralGalaxies/GalaxyScenario.cs`) writes `seed`, `densityPerMille`, `generatorVersion` and
`poolVersion` (`:510-517`), the edits (renames, favourites, by VBID), every slot group's slot map and materialized
system, parked systems and vessels (`PARKED/SYSTEM` by system VBID), the swap journal, the last trip, the travel
destination, and the layout (`LAYOUT`, `Pool/OriginRoot.cs` `SaveLayout`). Progress records live under each parked
system by body VBID (`Persistence/ProgressRecords.cs`).

- **Already galaxy-safe:** everything keyed by VBID (all of the above). The layout's star anchor is a VBID plus its
  galactic position (`GalaxyLayout.cs:49-57`); gap records name their nearest star by VBID.
- **Needs a galaxy:** the layout's point anchor, "point sx sy sz lx ly lz ox oy oz", is a position in home's grid only.
  An eleventh part (the galaxy seed) can be added; a ten-part line keeps meaning home.
- **New keys:** `universeVersion` (§4.4) and a switch for other galaxies; a "galaxies visited" list.
- **Old saves:** with no `universeVersion` they gain the universe on load. Home's stars, systems and layout are the same,
  so nothing they hold moves.
- **Older builds reading new saves:** a group showing a foreign system re-applies its stored bodies (`MATERIALIZED`
  holds exact values), but the layout would place its star as if it were a home star at that sector
  (`GalaxyObjects.PositionOf` falls back to the home generator for unknown VBIDs, `Systems/GalaxyObjects.cs:95-104`).
  Not supported, as `PoolTable` v4 saves are not.
- **The home check ignores the seed.** `HomeSystem.IsHome` compares only the star index and sector
  (`Core/Sky/HomeSystem.cs:24`), and `GalaxyObjects.PositionOf` places any VBID that passes it at home "whatever the
  generator's seed" (`Systems/GalaxyObjects.cs:101-102`). It is called 49 times in 23 files (the travel code, the
  Tracking Station, the sky, the root), each relying on a seed check made earlier. No generated star has the reserved
  index, so nothing goes wrong today; but code that builds `HomeSystem.Id(seed_k)` for another member, by analogy with
  `GalacticCentre.Id(seed)` (which is meant per galaxy), would name Kerbol. `IsHome` should take the universe and
  compare the seed with member 0's, and a Core test should show that no other member's VBID ever resolves as home.
- **The six refusals of other seeds** become resolutions: `TripKind.cs:213`, `Navigation.cs:51`,
  `UI/DetailPane.cs:192-194`, `Browse/JumpTarget.cs:55` (and `UI/Panels/GalaxyPanel.cs:504-507`),
  `Browse/FavoritesView.cs:147-151`, `Systems/GalaxyObjects.cs:40`.

### 4.4 Versions and pins
- `GeneratorVersion.Current` stays 1 (`Core/Determinism/GeneratorVersion.cs:10`): bumping it regenerates home.
- A new `Universe.Version` covers the catalogue (roles, ranges, derived seeds) and every non-home model. Saves record
  it. Shipped behaviour is frozen; a fix keeps the old path behind the version, so a save whose vessels sit in a galaxy
  keeps that galaxy's stars.
- Adding a galaxy type that had no model before changes nothing for existing saves (no vessel could be there), so stage
  B's models need no version bump if the catalogue already listed those members.
- `KspMapper.Version` is not needed for black holes: their SOI goes through `GalaxyObjects.PoolFor`, as the home
  centre's does (DS11).

### 4.5 If the universe were endless
With a finite catalogue, any foreign seed resolves by the seed → member map. In an endless universe the map cannot be
built, and a seed cannot be inverted to its galaxy's address. Two ways out: a save registry of every galaxy address
the save has referenced (seed → address, a few bytes each), or a VBID that carries the address (option B above).
Derived seeds keep both open: an address can be any hashable tuple (a cell and an index) without changing VBIDs.

## 5. Positions and precision

### 5.1 Frames
- **Universe frame:** home's galactic frame (galactocentric light-years, +Z north; `Core/Model/SectorCoord.cs:6-11`).
  Home's sky and layout keep exactly the frame they have.
- **A member's frame:** its own galactocentric frame, with its own sector grid. Its centre in the universe frame is
  whole light-years (`long` × 3, exact); its orientation three fixed-point angles (inclination, position angle, spin)
  turned into a `SkyRotation` with `DetMath.Sin/Cos` (`Core/Sky/SkyFrame.cs:26-31` already does this), so every
  runtime builds the same rotation.
- **A place:** (member, `GalaxyPosition` in its grid). `SectorCoord` is three `long`s (`SectorCoord.cs:14-16`), so a
  place 1e8 ly from a member's centre is still exact (sector index 1.6e6); a ship between galaxies has a place in the
  nearest member's grid.

### 5.2 Galaxy-local first, then the offset
For a star S in member B and an anchor in member A (layout frame = home's sky frame H, metres; `GalaxyLayout.cs:200-205`
does the first case today):

- **Same member (A = B):** `Δ = H · R_A · (sector-first delta from the anchor to S) · m/ly − anchor offset`. The
  delta is small near the player and exact to its own double step, as now.
- **Different members:** `Δ = H · [(C_B − C_A) + R_B · g_S − R_A · g_anchor] · m/ly − anchor offset`, where C are the
  whole-light-year centres (an exact integer difference) and g the galactocentric positions in light-years
  (sector × size + local; up to about 1e5 ly with steps of about 1e-11 ly).

**Arithmetic** (derived, `mg_numbers.txt`; a double's step is `2^(floor(log2 x) − 52)`):

| Distance | Metres | Double step | What sits there |
|---|---|---|---|
| 1 ly | 9.5e15 | 2 m | a near star |
| 26,900 ly | 2.5e20 | 33 km | home's galactic centre seen from home |
| 87,000 ly | 8.2e20 | 131 km | the home galaxy's far edge (tested, flying step 2) |
| 160,000 ly | 1.5e21 | 262 km | the large cloud |
| 2.5 Mly | 2.4e22 | 4,200 km | the big spiral |
| 5 Mly | 4.7e22 | 8,400 km | the far side of a Local Group |
| 54 Mly | 5.1e23 | 67,000 km | a Virgo-like cluster |
| 1e24 m (106 Mly) | 1e24 | 134,000 km | |
| 1 Gly | 9.5e24 | 1.1e6 km | |
| 1e26 m | 1e26 | 1.7e7 km | |

- **The sum's rounding** for different members: at a 1.6e5 ly offset the step is 2.9e-11 ly (2.8e5 m); at 2.5e6 ly,
  4.7e-10 ly (4.4e6 m); at 1e7 ly, 1.9e-9 ly (1.8e7 m). That is the error in where a body of another galaxy sits:
  one part in 1e16, harmless for something 1e21 m away.
- **Nothing near the player crosses galaxies.** The anchor is always in the player's galaxy (or a point in the nearest
  member's grid), and every body within physics range is placed by the same-member path. With members kept apart
  (§1.4), no two galaxies' stars are near each other; even if they were, a satellite's stars and its host's would
  differ by a few hundred kilometres of rounding at 1e5 ly, harmless for stars light-years apart.
- **Never one big double.** A universe position collapsed to metres from home's centre (2.4e22 m) would have a
  4,200 km step for the player's own system. The rule of `GalaxyPosition` ("never collapse a galaxy position into one
  large double", `Core/Model/GalaxyPosition.cs:8-10`) extends to the universe.

### 5.3 The root across galaxies
- **What is known** (flying plan steps 0–2, research 29): with the root moved to the player's star, orbits, landers
  (within 4 mm), gap pairs (0.1 mm), the Space Center, the Tracking Station and main-menu reloads are clean with Kerbol
  8.2e20 m away. Stock's float distance code (`Vector3.magnitude` squares in single precision) overflows beyond
  1.84e19 m (`acs/FlightIntegrator.cs:1336`, research 29 §1.2); `ActiveStar` keeps the local star as the sun body, and
  a ship 2e19 m from Kerbol read nothing non-finite (flying step 0b, R7).
- **What is new:** Kerbol and its system, and the other slot group's star when it shows another galaxy, at 1.5e21 to
  5e22 m from the root.
  - Their positions have steps of 262 km to 8,400 km. Nobody is near them, and home vessels are kept relative to their
    bodies (on rails) or as exact gap records (`LAYOUT/GAP`), which the R12 fix made independent of root moves.
  - Orbits about the root at those radii (μ = 1e15, `OriginRoot.cs:46`) have periods of 1e25 to 1e27 s and speeds below
    1e-3 m/s: frozen, as the layout wants.
  - Scaled space divides by 6,000: 2.5e17 to 8e18 scaled units, far beyond the scaled camera's far clip (1e9 units,
    deep-sky probe C0.7), so nothing there is drawn. Unity might still reject bounds that large ("Invalid AABB" class
    of errors; UNVERIFIED, never seen at 8.2e20 m / 6,000 = 1.4e17).
  - **A second float line.** A float's square overflows past 1.84e19; in scaled space that is 1.84e19 × 6,000 = 1.1e23
    m from the root. Stage B's farthest body (5e22 m) stays below it; stage C's nearest groups (3.6 Mpc, 1.1e23 m)
    reach it. Local space crossed its own line (1.84e19 m) in the flying plan with nothing breaking but
    `distanceToSun`, so this one is probably harmless too; probe M0.1's 1e24 m case crosses it on purpose.
  - CommNet works in doubles; a 2.4e22 m link has no signal, as intended.
  - The flying plan already keeps an unseen slot group's scaled renderers off (`Pool/DormantGroups.cs`, R13); Kerbol
    could get the same treatment while the player is in another galaxy, if needed.
- **Probe M0.1** (plan step 0) moves the anchor to 1.5e21, 2.4e22 and 1e24 m from Kerbol on today's code (a point
  anchor with a large sector: `SectorCoord` allows it) and reads exceptions, frame time, scenes, reloads and the return
  home. Until it runs, "unchanged" is the expectation, not a result.

### 5.4 The sky frame per galaxy
FD10 made every system's sky use home's frame (`SkyFrame.ForSystem` returns `Home`, `SkyFrame.cs:84-88`), so a loaded
star's body lies where every sky draws it. A system in member B is built in B's galactic directions, so its frame is
`R_B` followed by home's: `SkyFrame.ForSystem(star) = R_B.Then(Home)`. Then FD10 holds across galaxies, and Jump and
Cruise arrival aiming (which use the destination's frame) need no other change. Home's own frame is `R_0 = identity`
followed by `Home`: unchanged.

### 5.5 Where doubles are enough
| Use | Largest number | Enough? |
|---|---|---|
| Bodies near the player (KSP) | 1e13 m about the root (the anchor) | yes: 2 mm, as now |
| Bodies of other galaxies (KSP) | 5e22 m (stage B), 3e23 m (stage C) | yes: 8,400 km to 67,000 km, nobody near |
| Universe centres | 1e7 ly as `long` | exact |
| Cross-galaxy offsets | 1e7 ly as double light-years | yes: 1.9e-9 ly |
| UT | 1e12 s cap | yes (research 26); the clock itself is the limit (§8.2) |
| Shader uniforms (float) | the eye relative to one galaxy's centre: up to 2e7 ly at the universe level | yes for drawing: float steps of 2 ly at 2e7 ly, far below a pixel at that zoom. Never universe-absolute coordinates: the map already passes camera-relative values |
| Sky directions | unit vectors | yes |

The only place doubles would fail is a single universe-absolute double for something the player is near; the design
never forms one.

## 6. The sky

### 6.1 What can be seen
| Object, seen from | V | Size | Mean surface brightness (V mag/arcsec²) | To the eye |
|---|---|---|---|---|
| Large cloud from home | 0.1 | 10.75° × 9.17° | 22.5 | a bright patch |
| Small cloud from home | 2.3 | 4.7° × 2.7° | 22.0 | a fainter patch |
| M31-like from home | 3.4 | 3° × 1° core; disc traced to 5.2° × 1.1° | about 20–22 | a faint spindle |
| M33-like from home | 5.7 | 73′ × 45′ | low | only under excellent skies |
| Dwarf spheroidals | 7–11 | 0.2–2° | 23.5–28.3 | invisible |
| Home galaxy from the large cloud (derived) | about −3 | about 34° × 19°; the inner 3 kpc about 7° | as home's disc (surface brightness does not change with distance) | a tilted spiral nearly two hand-spans across |
| Home galaxy from a Fornax-like dwarf at 145 kpc (derived) | about −0.6 | about 12° | as above | a large spiral |
| Home galaxy from the M31-like (derived) | about 3.0 | about 2.3° | as above | a spindle or a disc |

Sources: Messier and NGC pages (http://www.messier.seds.org/m/m031.html, http://www.messier.seds.org/m/m033.html,
http://www.messier.seds.org/xtra/ngc/lmc.html, http://www.messier.seds.org/xtra/ngc/smc.html); NED's 10.75° × 9.17° for
the LMC; LVDB mean surface brightness within r_h; a dark site's sky is V 21.9–22.05 mag/arcsec²
(https://www.ing.iac.es/astronomy/observing/conditions/skybr/skybr.html). The home galaxy's brightness from a cloud
uses the Milky Way's M_r and g − r from Licquia et al. 2015 (https://arxiv.org/abs/1508.04446); the sizes use a 15 kpc
disc radius and the cloud's 34° below the plane (LVDB coordinates). I found no published estimate to compare with.

- The clouds are about as bright per square arcsecond as a dark sky, which is why the eye sees them as soft patches.
  The deep-sky plan computed that our exposure draws 21 mag/arcsec² at about 1.6 % of full white (15 % after sRGB);
  22.5 is about a quarter of that, so the clouds would show as faint grey, in the eye look.
- External galaxies' stars are not seen: at the large cloud's distance modulus (18.5) its brightest supergiants are
  magnitude 9–12; at the big spiral's (24.4), 15 and fainter. Diffuse light is all the sky needs.
- **A zone of avoidance comes free:** the home galaxy's own dust, already integrated along every ray
  (`FarSkyDiffuse`), hides external galaxies near the band, as Maffei 1 and IC 10 are hidden behind the real one.

### 6.2 How the sky is built today
- Up to three views (home and one per slot group), each a 2048² cubemap far tier (16.8 MB on the GPU), a near tier of
  about 2,800 resolved stars, and sprites (`Rendering/SkyRenderer.cs:78-97`; deep-sky plan "Where it starts").
- The far tier's diffuse light comes from line integrals through `FarSkyModel` on a 256-cell grid per face, upsampled;
  steps of 64 ly inside the 256 ly resolve radius, then `max(32 ly, 4 % of s)`; rays stop when they leave the disc
  (`Core/Sky/FarSkyDiffuse.cs:9-20`). Its dust is anchored to home's radius (`FarSkyModel.cs:52-54`).
- The bake takes 3.7–5.2 s per view on a worker.

### 6.3 What must change
1. **The viewer's own galaxy by its model.** `FarSkyModel` relies on the disc being separable in height (a plane grid
   plus analytic vertical integrals). Spheroids are not separable; but dwarfs are small, so rays through them can
   integrate the 3D profile directly at little cost. Dust per type: none in spheroids, patchy in irregulars.
2. **Other galaxies as extended light.** For each member whose patch is bright enough to matter:
   - trace its light into the cube faces over its own angular box at the face resolution (0.044° per texel), with
     `GalaxyVolumeRenderer.Trace` for spirals (it already gives linear light along any ray from any galactocentric
     origin, `Core/Map/GalaxyVolume.cs:338-347`) and analytic profiles for spheroids and irregulars;
   - scale it so the patch's total flux matches the member's luminosity at its distance (the map's units are not
     photometric);
   - multiply by the viewer's galaxy's transmission along that direction;
   - leave colour to the eye look (deep-sky step 1), which desaturates light this faint.
   The volume renderer's own step schedule fits external views: it marches through the slab where the galaxy is, while
   `FarSkyDiffuse`'s `4 % of s` steps would be 6,400 ly long at 160,000 ly and skip a 2,000 ly thick disc.
3. **Resolution:** the far tier's diffuse grid (256 cells per face, 0.35° a cell) is too coarse for a 3° galaxy, so
   external galaxies are their own patches at face resolution: about 70 texels along a 3° spindle, 800 along the home
   galaxy seen from a cloud.
4. **Populations:** `FarSkyPopulation` (disc and halo luminosity functions) needs old and young variants: an old
   population has no bright blue stars, so a dwarf spheroidal's sky is sparse and red. The near tier's star colours
   come from `StarEstimate` (§3.4), so they follow once the population hook is in both copies.
5. **Dense galaxies:** a 256 ly sphere in a compact elliptical's core holds 3e8 stars at its real density (4.7 per ly³)
   or 7e7 at the cap (1 per ly³), against 4.8e6 at the home centre (research 19 §1). The home centre is already the
   sky's slowest case: its near tier tests 287,488 stars and keeps 40,000 in 523 ms (deep-sky C0.5). The resolve radius
   must come from a star budget, as research 19 §1 found for the map: 21 ly holds 40,000 stars at 1 per ly³.
6. **Cost** (estimate, UNVERIFIED; plan M0.3 measures): an external galaxy's patch is its texel count times its march
   steps. From home: the two clouds (about 0.2 % and 0.04 % of the sky) and two spirals (under 0.01 %) are under 1e6
   rays in all. From a cloud, the home galaxy covers about 3 % of the sky: about 6e5 texels at face resolution with
   about 64 steps each, a few tenths of a second on 12 threads. Memory: nothing new on the GPU (same faces).

### 6.4 The volumetric map shader and several galaxies
`PGMapVolume` takes the eye in galactocentric light-years and one galaxy's shape as uniforms (`_PGEye`, `_PGShape`,
`_PGBulge`, two 2D layers; `unity/PGShaders/Assets/Shaders/PGMapVolume.shader:68-80`) and draws as one full-screen pass
at half resolution (`GalaxyMap/GalaxyMapScene.cs:420-448`), 0.9–1.5 ms on Direct3D 11 (deep-sky step 5).
- **Several galaxies** are several draws, each with the eye transformed into that galaxy's frame (`R_B⁻¹ · (eye −
  C_B)`, computed in double, passed as float) and its own layers. Galaxies barely overlap on screen except a satellite
  in front of its host, so far-to-near order with each pass's transmission composes correctly.
- **Cost** scales with the pixels a galaxy covers: limit each draw to its screen rectangle. Below about 64 px a galaxy
  is an impostor (its face-on image or projected profile, turned by its orientation); only the two or three largest on
  screen are marched.
- **Types:** spirals reuse the two layers (about 22 MB each at 1024² with mips; 256² for small ones); spheroids need no
  texture (an analytic profile branch in the shader); irregulars need knots (a few dozen Gaussians as uniforms, or a
  small 3D texture; the 32³ noise exists, `GalaxyVolumeNoise`).
- Any shader change means a bundle rebuild (Unity 2019.4.18f1, never while KSP runs), shared with the deep-sky and
  surface-features work.

## 7. The galaxy map
- **Today:** one galaxy; the camera's focus is a `GalaxyPosition`, its width from 5e-11 to 200,000 ly
  (`GalaxyMapCamera.cs:34-35`); four tiers (image or volume, clouds, resolved stars up to about 250,000, labels), built on
  `MapWorker`'s thread; positions translated from the camera in double each frame.
- **A universe level:**
  - Widen the view to 2e6 ly (stage A) or 2e7 ly (stage B). Above about three times the focused galaxy's diameter,
    show every member as a marker with its name and type, its look (impostor or volume) and a "you are here" ring.
  - **The focus** becomes (member, `GalaxyPosition`). Zooming in on another member flies the camera there and moves
    the focus into its grid; its stars resolve, and home's tiers are dropped. With members kept apart (§1.4), each
    place belongs to at most one galaxy; between galaxies the focus stays in the nearest one's grid.
  - **Picking:** members by their screen disc; stars only in the focused member.
  - **Lists and search:** a galaxy list (name, type, distance, size, stars, visited) and galaxy IDs and foreign VBIDs in
    the search box.
- **Performance:** about 100 members are 100 markers; their images and layers bake on the map worker when first seen
  (about 130 ms each for spiral layers, deep-sky step 5) and stay cached under a byte budget; the volume budget (≤ 2 ms
  GPU) is shared by at most three marched galaxies.

## 8. Travel

### 8.1 Times
Game time and real time at 100,000× warp (derived, `mg_numbers.txt`; Julian years; a KSP year is 9.2e6 s):

| To | At 30 c | At 1,000 c | At 1e5 c |
|---|---|---|---|
| Large cloud, 160,000 ly | 1.7e11 s, 5,300 yr, 19.5 days real | 5.0e9 s, 160 yr, 14 h | 5.0e7 s, 1.6 yr, 8 min |
| Small cloud, 200,000 ly | 2.1e11 s, 24 days real | 6.3e9 s, 18 h | 6.3e7 s, 11 min |
| Big spiral, 2.5 Mly | 2.6e12 s, 83,000 yr: past the 1e12 s limit | 7.9e10 s, 2,500 yr, 9 days real | 7.9e8 s, 25 yr, 2.2 h |
| Small spiral, 2.73 Mly | 2.9e12 s: past the limit | 8.6e10 s, 10 days real | 8.6e8 s, 2.4 h |
| A group's far side, 5 Mly | 5.3e12 s: past the limit | 1.6e11 s, 18 days real | 1.6e9 s, 4.4 h |
| Nearest other group, 12 Mly | 1.3e13 s: past the limit | 3.8e11 s, 44 days real | 3.8e9 s, 10.5 h |

At 1 c the large cloud is 5.0e12 s away and the big spiral 7.9e13 s.

### 8.2 The clock and the UT budget
- Research 26: KSP's 1× clock is right to 2.3e-5 below 3.4e10 s, off by 0.098 % from 2.75e11 s, 2.3 % slow from 4.4e12 s,
  17–56 % wrong from 3.5e13 s, and stopped from 2.81e14 s; a packed vessel near you drifts 2.2 m/s in low orbit at
  1e12 s. The planner refuses plans past 1e12 s (`TravelSettings.cs:32`). The date display, which threw past 2e16 s, is
  fixed on `main` (`StockFixes/DateOverflow.cs`, PR #8).
- **UT is a budget the save shares.** Every trip's time adds to it: at 30 c six trips to the large cloud (1.7e11 s
  each) reach the limit; within the galaxy, 35 trips to the centre at 30 c (2.8e10 s) do. Kerbal Alarm Clock's display
  already breaks at 2.1e9 s (research 26 §6).
- So intergalactic time costs must be small gameplay durations. Light-travel times are not an option: 7.9e13 s to the
  big spiral is where the clock runs a fifth wrong.

### 8.3 Ways between galaxies
| Means | Works today? | Fits the clock? | Notes |
|---|---|---|---|
| Rockets | no | no | 3.5 ly is already 3.3e12 s at 10 km/s |
| Warp drives (flying step 5) | not built | the clouds at 30 c, at a sixth of the budget each; nothing else below 1,000 c | Blueshift's multiplier raises speed; a forum report of trouble at 100,000 (research 28 §4.3). The approach guard and records must work across galaxies; nothing else is needed |
| Cruise (0.15 c) | refuses other galaxies | no: 1.1e6 years to the cloud | keep refusing, with the reason |
| Jump (one KSP day) | refuses other galaxies (`TripKind.cs:213`) | yes | the trip transaction does not care how far; only the layout and the resolver do |
| Wormholes (flying plan W1–W7) | not built | yes (W5: a jump day and the Δv to reach it) | "fixed two-way pairs from the seed, any distance apart" (W3) already allows intergalactic pairs; a guaranteed pair per galaxy, like the centre's C6 |
| Anomalies (W6) | not built | yes | one-way rifts, or none in v1 |

Wormholes are the intended way: they make distance irrelevant without pretending the trip was fast, and the flying plan
already designed them. Jump is the bridge until they exist.

### 8.4 What a time skip does at these scales
- With a jump day per transit, a career crosses galaxies with the same clock effects as any Jump: alarms fire,
  contract deadlines inside the skip fail (accepted by the owner in P4).
- Parked systems propagate on load as now (orbits carry their epoch). Nothing in another galaxy moves relative to its
  star while the player is away; galaxies never move (no motion is modelled).

### 8.5 Career and records
- Progress and World-First records already travel with their system by body VBID (`Persistence/ProgressRecords.cs`), so
  each system in any galaxy pays its firsts once, with no change.
- Science subjects and crew XP are keyed by slot name (O11, O13): shared across systems and galaxies alike.
- Contracts are home-only (O14). A galaxy-level milestone ("first arrival in a galaxy") is new; stock's progress
  tree can be extended by mods (UNVERIFIED for this mod), so a record kept in our scenario is the safe first version.

## 9. UI and records
| Place | Today | Change |
|---|---|---|
| Navigator, Galaxy tab (`UI/Panels/GalaxyPanel.cs`) | star lists of home's sectors; a foreign VBID gets a "Not in this galaxy" toast (`:504-507`) | a galaxy picker and a galaxy list; star lists per member; the jump box switches galaxy and jumps |
| Search, `JumpTarget` (`Browse/JumpTarget.cs:47-78`) | VBIDs, sectors and "PG" names, against one seed | any member's VBIDs, galaxy IDs, and "PG<k>" names |
| Detail pane (`UI/DetailPane.cs:192-194`) | "This belongs to another galaxy." | the star's details, with its galaxy's name |
| Favourites (`Browse/FavoritesView.cs:147-151`) | other seeds counted as hidden, kept in the save | listed, with a galaxy column |
| Travel tab and destination (`Navigation.cs:51`) | refused | allowed per the means above |
| Tracking Station (`TrackingStation/TrackingList.cs` and others) | star → planet → vessel; star and body filters; "Systems in KSP" | a galaxy level above stars when more than one galaxy holds vessels; a galaxy filter; galaxy names in "Systems in KSP" |
| Vessel ledger (`Persistence/VesselLedger.cs`) | checks vessels after every scene load | nothing galaxy-specific |
| Flight records (flying step 4, being built) | a destination star VBID | the same; the approach guard's star query runs in the destination's member |
| Galaxy context (`UI/GalaxyContext.cs:54-60`) | one generator per (seed, density) | a universe context: per-member generators on demand |

## 10. Cost
| Item | Memory | CPU | When |
|---|---|---|---|
| Catalogue (about 100 members) | a few kB | microseconds | at load |
| Per-member generators | small (a `SpiralArms` and parameters) | as today per sector | on demand |
| `FarSkyModel` per viewer galaxy | about 4.7 MB (768² plane grid of two floats) | grid build on a worker | per sky view; cache of 2 (`FarSkyModel.cs:31-33`) |
| External galaxies in a sky | none extra on the GPU | well under 1 s per view (estimate, M0.3) | per sky bake |
| Map layers per spiral member | about 22 MB GPU at 1024²; 1.4 MB at 256² | about 130 ms bake | first time seen; byte-budgeted cache |
| Map impostors | about 1 MB each at 512² | small | first time seen |
| Map universe level per frame | — | 100 markers, at most 3 marched volumes (≤ 2 ms GPU) | while open |
| KSP bodies, pool, startup | none | none | — |

Startup does not change: no new bodies, nothing generated before a save loads.

## 11. Dependencies and conflicts
- **Flying plan steps 4–6** (step 4 being built on `flying-step4`): they rewrite the anchor, the approach guard and
  flight records in `Pool/OriginRoot.cs` and `Core/Flight/`, the same code §5 generalizes. Build after they merge.
- **Wormholes** (flying plan "Later", W1–W7; their looks are deep-sky step 6): the intended means between galaxies.
  Not needed for stage A's first release (Jump bridges), needed before Jump goes behind a setting.
- **Deep-sky step 1 (the eye look):** decides how faint extended light is coloured; external galaxies are exactly
  that. Best before the sky work here.
- **Deep-sky step 8 (central black hole, merged):** the resolver and `GalacticCentre` are what MG9 generalizes.
- **Surface features** (`docs/surface-features-plan.md`, accepted, a later ultracode session):
  - `SystemGenerator.cs`: neither plan adds draws; this one adds a population hook around `:40-41`, which surface
    features do not edit (SFD1 computes its state elsewhere).
  - `tests/golden/sectors.txt` and `GoldenCheck`: both add or regenerate sections; regenerate after each merge, never
    hand-merge.
  - The planet state (research 30 §3) reads age and metallicity, so other galaxies' populations flow into surfaces
    with no change there; but its variety audit and forbidden-combination tests sample home only, and should add a
    sample per galaxy type once models exist.
  - `KspMapper` (W25), `BodyReskinner` (W29), shader bundles (W41): small or no overlap (black-hole SOIs go through
    `GalaxyObjects.PoolFor`; bundles one branch at a time).

## 12. Risks and unknowns
- **Kerbol far from the root** (M0.1): Unity's bounds checks, stock per-frame loops over all bodies, the Tracking
  Station's body list at 2.4e22 m. UNVERIFIED; the dormant rule is the fallback.
- **Model fidelity:** Sérsic deprojection coefficients (§3.3) and the elliptical populations' exact metallicities are
  from memory or secondary sources; step 2 checks them before anything ships, and once shipped they are frozen.
- **The sky inside dense galaxies:** the near tier's star budget (§6.3 item 5) is new code in a path the central black
  hole already found slow.
- **A lookup site missed:** a panel showing a foreign star as unknown. Deep-sky's DS9 resolver pattern and a Core test
  over every lookup prevent it, as for the centre.
- **Two groups in two galaxies** (home's system in one, a cloud's in the other): nothing in the double pool forbids it,
  and the layout handles it; the far group is 1.5e21 m away and dormant. Tested in plan step 3.
- **The UT budget** (§8.2) is a design limit, not a bug: players with fast drives can spend it. The plan warns, it
  does not prevent.

## Sources
Astronomy (all fetched or checked by the research agent on 2026-12-09 unless marked):
- Local Volume Database: https://github.com/apace7/local_volume_database; Pace 2024, https://arxiv.org/abs/2411.07424
- McConnachie 2012: https://arxiv.org/abs/1204.1562
- Karachentsev et al. 2005 (Local Group and nearby groups): https://arxiv.org/abs/astro-ph/0410065
- Karachentsev et al. 2013, Updated Nearby Galaxy Catalog: https://arxiv.org/abs/1303.5328
- Pietrzyński et al. 2019 (LMC distance): https://arxiv.org/abs/1903.08096
- Graczyk et al. 2020 (SMC distance): https://ui.adsabs.harvard.edu/abs/2020arXiv201008754G/abstract
- Li et al. 2021 (M31 distance): https://arxiv.org/abs/2107.08029
- Breuval et al. 2023 (M33 distance): https://arxiv.org/abs/2304.00037
- Bland-Hawthorn & Gerhard 2016 (Milky Way): https://arxiv.org/abs/1602.07702
- Tamm et al. 2012 (M31 mass): https://arxiv.org/abs/1208.5712
- Courteau et al. 2011 (M31 structure): https://arxiv.org/abs/1106.3564
- Corbelli et al. 2014 (M33 mass): https://arxiv.org/abs/1409.2665
- M33 scale length (secondary): https://arxiv.org/abs/1106.4704
- Erkal et al. 2019 (LMC mass): https://arxiv.org/abs/1812.08192
- van der Marel 2001 (LMC disc): https://arxiv.org/abs/astro-ph/0105340
- SMC stellar mass disagreement: https://arxiv.org/abs/astro-ph/0312462
- Mei et al. 2007 (Virgo distance): https://arxiv.org/abs/astro-ph/0702510
- Nair & Abraham 2010: https://arxiv.org/abs/1001.2401
- Masters et al. 2011 (Galaxy Zoo bars): https://core.ac.uk/download/29578459.pdf
- Eskridge et al. 2000 (near-infrared bars): https://arxiv.org/abs/astro-ph/9910479
- Buta et al. 2015 (S4G arm classes): https://arxiv.org/abs/1501.00454
- Arm classes in SDSS, 2024: https://arxiv.org/abs/2410.07676
- Dressler 1980 as summarised: https://arxiv.org/abs/astro-ph/9708058
- Nadler et al. 2020 (satellite predictions): https://arxiv.org/abs/1912.03303
- SAGA 2024: https://arxiv.org/abs/2404.14498
- Dwarf gas and distance: https://arxiv.org/abs/1410.0028, https://arxiv.org/abs/2206.11907
- Graham & Worley 2008: https://arxiv.org/abs/0805.3565
- Disc thickness and truncation: https://arxiv.org/abs/astro-ph/0109480
- Thuan & Gott 1975: https://www.nature.com/articles/257774a0.pdf
- Padilla & Strauss 2008: https://arxiv.org/abs/0802.0877
- van der Wel et al. 2014: https://arxiv.org/abs/1404.2844
- Shen et al. 2003: https://arxiv.org/abs/astro-ph/0301527
- Kennicutt 1981 pitch angles, via https://arxiv.org/abs/astro-ph/0203220; scatter https://arxiv.org/abs/1812.06010
- Davis et al. 2017 (pitch and black hole): https://arxiv.org/abs/1707.04001
- Prugniel & Simien 1997 (not fetched; coefficients from memory): https://ui.adsabs.harvard.edu/abs/1997A%26A...321..111P
- Gallazzi et al. 2005: https://arxiv.org/abs/astro-ph/0506539
- Thomas et al. 2005: https://arxiv.org/abs/astro-ph/0410209
- Kirby et al. 2013: https://arxiv.org/abs/1310.0814
- Weisz et al. 2014: https://arxiv.org/abs/1404.7144
- Harris & Zaritsky 2009 (LMC star formation): https://arxiv.org/abs/0908.1422
- M31 star formation: https://science.nasa.gov/missions/hubble/nasas-hubble-shows-star-formation-in-andromeda-galaxy-winding-down/,
  https://arxiv.org/abs/astro-ph/0306149
- Kormendy & Ho 2013: https://arxiv.org/abs/1304.7762
- McConnell & Ma 2013: https://arxiv.org/abs/1211.2816
- GRAVITY 2022 (Sgr A*): https://www.aanda.org/articles/aa/abs/2022/01/aa42465-21/aa42465-21.html
- Bender et al. 2005 (M31 black hole): https://arxiv.org/abs/astro-ph/0509839
- Gebhardt et al. 2001 (M33 limit): https://arxiv.org/abs/astro-ph/0107135
- Han et al. 2025 (LMC black hole): https://arxiv.org/abs/2502.00102
- Black holes in dwarfs: https://arxiv.org/abs/1911.09678
- Baldry et al. 2012: https://arxiv.org/abs/1111.5707
- Blanton et al. 2003: https://arxiv.org/abs/astro-ph/0210215; faint end https://arxiv.org/abs/astro-ph/0410164
- Licquia et al. 2015 (Milky Way luminosity): https://arxiv.org/abs/1508.04446
- SEDS pages: http://www.messier.seds.org/m/m031.html, http://www.messier.seds.org/m/m033.html,
  http://www.messier.seds.org/xtra/ngc/lmc.html, http://www.messier.seds.org/xtra/ngc/smc.html
- Night-sky brightness (ING): https://www.ing.iac.es/astronomy/observing/conditions/skybr/skybr.html

Other software (behaviour only):
- SpaceEngine: https://spaceengine.org/manual/faq/, https://spaceengine.org/news/blog120306,
  https://spaceengine.org/news/blog251118, https://spaceengine.org/
- Elite Dangerous: https://www.elitedangerous.com/explore; forum https://forums.frontier.co.uk/goto/post?id=3137765

Project: research 10, 19, 26, 28, 29, 30; `docs/flying-plan.md`; `docs/deep-sky-plan.md`;
`docs/surface-features-plan.md`; `docs/determinism.md`; `docs/how-it-works.md`.
