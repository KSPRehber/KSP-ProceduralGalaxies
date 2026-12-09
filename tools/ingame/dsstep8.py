"""Deep-sky plan step 8 in game: the central black hole's plugin part (docs/deep-sky-plan.md, "Central black hole"), through
Dev/CentreProbe.cs (/centre, /centre/look, /centre/navigator, /centre/soi-gate) and the map, travel, deep-sky and P5 routes.

Install: Looks-Singularity (Singularity 0.994) for everything; Fly-3 (no Singularity) for `nosing`. Save: pgcentre only, a
fresh copy of pgtravel that `setup` makes. The script never loads pgtest or pgrings and refuses to run while either is loaded.

Writes dsstep8.json and shots/ to PG_TEST_OUT (default tools/ingame/out/dsstep8). Each check prints PASS or FAIL; RECORD
lines are for a person to judge (the pictures).

Usage: python3 dsstep8.py <case> [<case> ...]
  setup  copies pgtravel to pgcentre and loads it in the Tracking Station
  c01    Apply: the centre in group 0. GM, radius, SOI 5e13 m (also after a scene change), the Hill sphere, S2 on its orbit,
         the light body; vessels at Kerbol and in group 1 unaffected; FD20 lets it load; no exceptions
  nav    the navigator (the centre in sector 0.0.0's list, found by name from another sector, jumped to by VBID), the
         Travel tab's destination line, the galaxy map's marker at 2 000 and 200 000 ly with its pick, the Tracking Station
  c07    Singularity at gravity 2.36e10 with the centre's disc: map views from 1e13 m and 1e12 m in the eye and photo
         looks, frame time, the camera's clip planes
  c06    S2 as the light: a vessel with solar panels 2e11 m from the black hole, with S2 at periapsis and at apoapsis: the
         light body, sunBody, flux against L / 4 pi d^2, panel output, the light's direction; pictures of S2 and toward it
  c03    Speed: the crewed traveller off rails at 1e5, 1e6 and 1.5e7 m/s relative to the black hole: parts attached, orbit
         readout steady, F5/F9 keeps the orbit
  c04    Plunge: from rest at 4.5e13 m, a 15 km/s prograde node gives a periapsis near 10 radii; the post-burn orbit
         warped through periapsis
  c02    Fall: a probe at rest at 0.8 x the SOI, warped at 100 000x: finite orbit; then the last 2e4 s to impact at
         100 000x: does it crash at the radius? (KSPCF is not installed: that variant is not run)
  c08    Jump: home -> the centre with today's arrival rule (entry 2e11 m, periapsis 10 radii), the readouts, and leaving
         the SOI later by warp
  flare  the owner's report (2026-12-09): S2 behind the black hole at 0 to 8 shadow radii, in the Tracking Station and in
         flight: BlackHoleFlare's reading, and pictures with it off (stock) and on
  nosing (Fly-3, no Singularity) the centre's plain look: the black body and the glowing ring, eye and photo looks; the
         flare views again (the fade at the black body's edge)
Order: setup flare c01 nav c07 c06 c03 c04 c02 c08; on Fly-3: setup c01 nosing.
C0.5 is offline: dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -- --bench-centre <dir>.
"""
import json, math, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "dsstep8"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "dsstep8.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, record, call, tp, active = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.active
ksp, status, pg = s2.ksp, s2.status, s2.pg
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]

SOURCE, SAVE = "pgtravel", "pgcentre"
s2.SAVE = SAVE
CENTRE = "G92678FBC1719A9CB/S0.0.0/2147483646"
NAME = "Saimo A*"
GM, RADIUS, SOI = 4.874e24, 4.608e9, 5e13
S2_SMA, S2_ECC, S2_PERIOD = 1.390e13, 0.884649, 1.475e8
TRAV, PROBE = "P4T2-trav", "P4T2-home"
C = 2.99792458e8


def guard(name=SAVE):
    st = ksp.state()
    if not st.get("save") and os.path.isdir(os.path.join(ksp.root, "saves", name)):
        ksp.load_save(name, scene="TRACKSTATION"); time.sleep(8)
        st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name])


s2.guard = guard


def centre():
    return call("/centre")


def bh_slot(c=None):
    return ((c or centre()).get("blackHole") or {}).get("slot")


def s2_slot(c=None):
    return ((c or centre()).get("s2") or {}).get("slot")


def num(x):
    return float("nan") if x is None else x


def rel(a, b):
    return abs(a - b) / max(abs(b), 1e-300) if a is not None and b is not None else float("inf")


def texts():
    """Every on-screen uGUI text and control label (the bridge's /ui with texts)."""
    u = ksp.ui(texts=True)
    return [t.get("text") for t in u.get("texts") or [] if t.get("text")] + [e.get("label") for e in u.get("elements") or [] if e.get("label")]


def shot(name, wait=2.0):
    time.sleep(wait)
    s2.shot(name)


def errs_check(key, mark):
    e = s2.errors_since(mark)
    ex = s2.exceptions(e)
    nan = [x for x in e if "NaN" in x]
    verdict(key, not ex and not nan, (ex + nan)[:4] if (ex or nan) else "0 exception or NaN lines")
    return e


def quiet_view(hide_ui=False):
    """Before pictures: the navigator closed, the galaxy map's wheel hand-off off (a stray wheel notch over the window
    opened it once), and with hide_ui the game's UI hidden as F2 does (POST /centre/ui, when the build has it)."""
    try:
        call("/travel/ui", {"open": "false"}, tries=3)
    except Exception:
        pass
    call("/gmap/handoff", {"enabled": "false"}, tries=3)
    if (s2.galaxy() or {}) and (call("/gmap", tries=3) or {}).get("open"):
        call("/gmap", {"action": "close"}); time.sleep(2)
    if hide_ui:
        set_ui(False)


def set_ui(shown):
    try:
        return call("/centre/ui", {"hidden": "false" if shown else "true"}, tries=2)
    except Exception as e:
        print("no /centre/ui in this build:", e, flush=True)


def show_ui():
    set_ui(True)


def camera(body, radii=8, heading=30, pitch=20):
    return call("/map-camera", {"body": body, "distanceRadii": radii, "headingDeg": heading, "pitchDeg": pitch})


def bh_status():
    return call("/deepsky/blackholes")


def sing_entry(slot, d=None):
    for e in ((d or bh_status()).get("singularity") or {}).get("slots") or []:
        if e.get("slot") == slot:
            return e
    return {}


def wait_for(fn, pred, timeout=20, step=0.5):
    t0, d = time.time(), {}
    while time.time() - t0 < timeout:
        d = fn()
        if pred(d):
            return d, True
        time.sleep(step)
    return d, False


def system_in(group):
    for g in (s2.galaxy().get("groups") or []):
        if g.get("group") == group:
            return g.get("system")
    return None


def load_centre():
    s2.to_ts()
    if system_in(0) != CENTRE:
        log("load.materialize", pg("/materialize", {"star": CENTRE, "group": 0}))
        time.sleep(12)
    return centre()


def group0(name):
    """PGSlot00..PGSlot39 belong to slot group 0 (PoolLayout: group 1's ProxyStar is PGSlot40)."""
    return name is not None and name.startswith("PGSlot") and name[6:].isdigit() and int(name[6:]) < 40


def vessel_orbits(c):
    return {v["id"]: v for v in c.get("vessels") or []}


def fly(name):
    pid, where = s2.find(name)
    if pid is None:
        raise RuntimeError("no vessel " + name)
    if where != "flight":
        raise RuntimeError("%s is parked (%s)" % (name, where))
    return s2.fly(name)


def vessel():
    return centre().get("vessel") or {}


def sample(n=5, every=2.0):
    rows = []
    for _ in range(n):
        v = vessel()
        rows.append({k: v.get(k) for k in ("mainBody", "parts", "speed", "sma", "ecc", "peR", "apR", "radius", "finite", "packed", "situation")})
        time.sleep(every)
    return rows


def teleport_ellipse(rp, ra, mna, inc=0.0, body=None):
    t = tp("teleport", {"shape": "ellipse", "body": body or bh_slot(), "periapsisRadiusM": rp, "apoapsisRadiusM": ra,
                        "meanAnomalyDeg": mna, "inclinationDeg": inc, "watchS": 5})
    s2.wait_unpacked(40)
    time.sleep(2)
    return t


def time_to_pe(orbit):
    """Seconds to the next periapsis from an orbit dict (ecc, trueAnomalyDeg, period)."""
    e, nu, P = orbit["ecc"], math.radians(orbit["trueAnomalyDeg"]), orbit["period"]
    E = 2 * math.atan2(math.sqrt(1 - e) * math.sin(nu / 2), math.sqrt(1 + e) * math.cos(nu / 2))
    M = E - e * math.sin(E)
    M %= 2 * math.pi
    return (2 * math.pi - M) / (2 * math.pi) * P


def time_to_radius(v, r):
    """Seconds until the vessel's orbit (dict with sma, ecc, trueAnomalyDeg) next reaches radius r outbound; None if never."""
    a, e, nu = v.get("sma"), v.get("ecc"), math.radians(v.get("trueAnomalyDeg") or 0)
    if a is None or e is None:
        return None
    if e < 1:
        if a * (1 + e) < r:
            return None
        n = math.sqrt(GM / a ** 3)
        E_r = math.acos(max(-1.0, min(1.0, (1 - r / a) / e)))
        E_n = 2 * math.atan2(math.sqrt(1 - e) * math.sin(nu / 2), math.sqrt(1 + e) * math.cos(nu / 2))
        t_r, t_n = (E_r - e * math.sin(E_r)) / n, (E_n - e * math.sin(E_n)) / n
        P = 2 * math.pi / n
        return (t_r - t_n) % P
    A = abs(a)
    n = math.sqrt(GM / A ** 3)
    F_r = math.acosh(max(1.0, (r / A + 1) / e))
    F_n = 2 * math.atanh(math.sqrt((e - 1) / (e + 1)) * math.tan(nu / 2))
    return (e * math.sinh(F_r) - F_r) / n - (e * math.sinh(F_n) - F_n) / n


def skip_in_ts(dt):
    s2.to_ts()
    r = tp("skip", {"dt": dt})
    time.sleep(6)
    return r


# ------------------------------------------------------------------ cases

def setup():
    if ksp.state().get("save") == SAVE:
        s2.scene("MAINMENU", save=False); time.sleep(5)
    src, dst = os.path.join(ksp.root, "saves", SOURCE), os.path.join(ksp.root, "saves", SAVE)
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns("Backup", "*.loadmeta"))
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(10)
    guard()
    c = centre()
    log("setup", {"save": ksp.state().get("save"), "centre": {k: c.get(k) for k in ("ok", "id", "s2Id", "group", "expected", "looks")},
                  "groups": s2.galaxy().get("groups")})
    verdict("setup.route", c.get("ok") is True and c.get("id") == CENTRE, "GET /centre answers for %s" % c.get("id"))


def c01():
    guard()
    s2.to_ts()
    before = centre()
    mark = ksp.mark("ds8-c01")
    c = load_centre()
    log("c01.centre", {k: c.get(k) for k in ("group", "blackHole", "s2", "s2DistanceM", "s2FromOrbitDistanceM", "light", "looks", "expected")})
    b, s = c.get("blackHole") or {}, c.get("s2") or {}
    o = s.get("orbit") or {}
    verdict("c01.group", c.get("group") == 0 and system_in(0) == CENTRE, "group 0 shows %s" % system_in(0))
    verdict("c01.gm", rel(b.get("gm"), GM) < 2e-3, "GM %s (expected %.4g)" % (b.get("gm"), GM))
    verdict("c01.radius", rel(b.get("radius"), RADIUS) < 2e-3, "radius %s m (expected %.4g)" % (b.get("radius"), RADIUS))
    verdict("c01.soi", b.get("soi") == SOI, "SOI %s m" % b.get("soi"))
    record("c01.hill", "hillSphere %s m (stock's own value not used: set to the SOI when the spec's is not finite)" % b.get("hill"))
    verdict("c01.s2orbit", s.get("referenceBody") == b.get("name") and rel(o.get("sma"), S2_SMA) < 2e-3 and abs(o.get("ecc", 0) - S2_ECC) < 1e-4
            and rel(o.get("period"), S2_PERIOD) < 3e-3,
            "S2 around %s: a %s, e %s, period %s s, now %s m out" % (s.get("referenceBody"), o.get("sma"), o.get("ecc"), o.get("period"), c.get("s2DistanceM")))
    verdict("c01.s2placed", rel(c.get("s2DistanceM"), c.get("s2FromOrbitDistanceM")) < 1e-6, "S2 where its orbit says")
    verdict("c01.lightBody", (c.get("light") or {}).get("lightOfBlackHole") == s.get("name"), c.get("light"))
    gate = call("/centre/soi-gate", {"star": CENTRE})
    verdict("c01.fd20", gate.get("soiGate") is None, gate)
    # SOI re-asserted after a scene change.
    s2.scene("SPACECENTER"); time.sleep(5)
    s2.scene("TRACKSTATION"); time.sleep(8)
    c2 = centre()
    b2 = c2.get("blackHole") or {}
    verdict("c01.soiAfterScene", b2.get("soi") == SOI and b2.get("hill") == b.get("hill") and b2.get("gm") == b.get("gm"),
            "after Space Center and back: SOI %s, Hill %s, GM %s" % (b2.get("soi"), b2.get("hill"), b2.get("gm")))
    # Vessels outside group 0 untouched (compare by id: orbit elements and epoch).
    a0, a1 = vessel_orbits(before), vessel_orbits(c2)
    diffs, checked = [], 0
    for vid, x in a0.items():
        y = a1.get(vid)
        if y is None or group0(x.get("mainBody")) or x.get("mainBody") != y.get("mainBody"):
            continue
        checked += 1
        for k in ("sma", "ecc", "inc", "lan", "meanAnomalyAtEpoch", "epoch"):
            if x.get(k) != y.get(k) and rel(y.get(k), x.get(k)) > 1e-9:
                diffs.append("%s %s %s -> %s" % (x.get("name"), k, x.get(k), y.get(k)))
    verdict("c01.othersUnaffected", checked > 0 and not diffs, "%d vessels outside group 0 compared; %s" % (checked, diffs[:4] or "no change"))
    errs_check("c01.noExceptions", mark)


def nav():
    guard()
    load_centre()
    mark = ksp.mark("ds8-nav")
    # Navigator: select the centre (opens the Galaxy tab on its sector).
    call("/nav", {"select": CENTRE, "open": "true"}); time.sleep(4)
    n = call("/centre/navigator")
    log("nav.select", n)
    row = n.get("centreRow")
    verdict("nav.listed", row is not None and row.get("name") == NAME and "Black hole" in (row.get("sub") or ""),
            "sector %s, row %s" % (n.get("focus"), row))
    verdict("nav.selected", n.get("selected") == CENTRE, n.get("selected"))
    labels = texts()
    verdict("nav.detailShown", any(NAME in l for l in labels), [l for l in labels if "A*" in l or "black hole" in l.lower()][:6])
    shot("nav-galaxy-tab-centre")
    # Search by name from another sector.
    call("/nav", {"select": s2.L, "open": "true"}); time.sleep(4)
    n = call("/centre/navigator", {"search": NAME.split()[0]}); time.sleep(3)
    n = call("/centre/navigator")
    log("nav.search", n)
    verdict("nav.search", any(r.get("id") == CENTRE for r in n.get("rows") or []), "from sector %s: %s" % (n.get("focus"), [r.get("name") for r in n.get("rows") or []][:6]))
    shot("nav-search-centre")
    # Jump by VBID (Enter).
    call("/centre/navigator", {"search": CENTRE, "submit": "true"}); time.sleep(4)
    n = call("/centre/navigator")
    verdict("nav.jumpVbid", n.get("selected") == CENTRE, "focus %s, selected %s" % (n.get("focus"), n.get("selected")))
    call("/centre/navigator", {"search": ""})
    # Travel tab.
    call("/nav", {"destination": CENTRE}); time.sleep(1)
    u = call("/travel/ui", {"open": "true"}); time.sleep(3)
    log("nav.travel", u.get("panel"))
    labels = texts()
    where = [l for l in labels if "Supermassive black hole" in l]
    verdict("nav.travelTab", bool(where) and any(NAME in l for l in labels), where[:3])
    shot("nav-travel-tab-centre")
    call("/travel/ui", {"open": "false"})
    call("/nav", {"clear": "true"})
    # Galaxy map: the marker at every width, and its pick.
    g = call("/gmap", {"action": "open"}); time.sleep(4)
    for width in (2000, 200000):
        call("/gmap/view", {"star": CENTRE, "width": width}); time.sleep(5)
        g = call("/gmap")
        marks = [m for m in g.get("blackHoles") or [] if m.get("id") == CENTRE]
        verdict("nav.gmapMarker.%d" % width, bool(marks), marks[:1] or [m.get("id") for m in g.get("blackHoles") or []][:4])
        shot("nav-gmap-%dly" % width)
        if marks and width == 2000:
            # Screen y in the snapshot is from the bottom (Unity's mouse coordinates), as ClickAt takes it.
            call("/gmap/click", {"x": marks[0]["x"], "y": marks[0]["y"]}); time.sleep(2)
            sel = call("/gmap").get("selected")
            log("nav.gmapPick", sel)
            verdict("nav.gmapPick", sel == CENTRE, "click at the marker (%.0f, %.0f) selects %s" % (marks[0]["x"], marks[0]["y"], sel))
    call("/gmap/view", {"star": CENTRE, "width": 0.05}); time.sleep(8)
    g = call("/gmap")
    log("nav.gmapSystem", {k: g.get(k) for k in ("systemLine", "systemNote", "blackHoles", "lock")})
    shot("nav-gmap-system")
    call("/gmap", {"action": "close"}); time.sleep(2)
    # Tracking Station list.
    labels = texts()
    record("nav.tracking", "Tracking Station labels with the centre's name: %s" % [l for l in labels if "Saimo" in l][:4])
    errs_check("nav.noExceptions", mark)


def c07():
    guard()
    c = load_centre()
    slot = bh_slot(c)
    mark = ksp.mark("ds8-c07")
    quiet_view(hide_ui=True)
    out = {}
    for look in ("eye", "photo"):
        call("/deepsky/blackholes/settings", {"lensing": "true", "photoLook": "true" if look == "photo" else "false"})
        camera(slot, radii=1e12 / RADIUS, heading=30, pitch=12)
        d, ok = wait_for(bh_status, lambda d: sing_entry(slot, d).get("attached"), timeout=30)
        e = sing_entry(slot, d)
        s = d.get("singularity") or {}
        verdict("c07.%s.attached" % look, ok and s.get("spheres") == 1 and e.get("centre") is True, "objects %s, spheres %s, entry %s" % (s.get("loadedObjects"), s.get("spheres"), e))
        verdict("c07.%s.gravity" % look, e.get("gravity") is not None and rel(e["gravity"], (RADIUS / 30000.0) ** 2) < 3e-3, "gravity %s" % e.get("gravity"))
        verdict("c07.%s.disc" % look, ("centre-" + look) in (e.get("disc") or ""), e.get("disc"))
        for dist, tag in ((1e13, "1e13"), (1e12, "1e12")):
            cam = camera(slot, radii=dist / RADIUS, heading=30, pitch=25)
            time.sleep(3)
            ft = call("/p5/frametime")
            dc = call("/deepsky/camera")
            out["%s.%s" % (look, tag)] = {"camera": cam, "frame": ft, "deepskyCamera": dc}
            sphere = e.get("enclosingScaled") or 0
            verdict("c07.%s.%s.notClipped" % (look, tag), (cam.get("distance") or 0) + sphere < (dc.get("far") or 0),
                    "camera %.4g scaled from the hole, lensing sphere %.4g, scaled camera's far clip %.4g" %
                    (cam.get("distance") or 0, sphere, dc.get("far") or 0))
            verdict("c07.%s.%s.frame" % (look, tag), (ft.get("p95Ms") or 1e9) < 33.3, "frame %s ms mean, %s ms p95" % (ft.get("meanMs"), ft.get("p95Ms")))
            record("c07.%s.%s" % (look, tag), "camera distance %s scaled (asked %.4g): shots/c07-%s-%s.png" % (cam.get("distance"), dist / 6000.0, look, tag))
            shot("c07-%s-%s" % (look, tag), wait=2)
    log("c07.views", out)
    show_ui()
    call("/deepsky/blackholes/settings", {"photoLook": "false"})
    errs_check("c07.noExceptions", mark)


def c06():
    guard()
    c = load_centre()
    slot, s2s = bh_slot(c), s2_slot(c)
    mark = ksp.mark("ds8-c06")
    fly(PROBE)
    tp("teleport", {"shape": "circular", "body": slot, "radiusM": 2e11, "watchS": 5})
    s2.wait_unpacked(40)
    out = {}
    for where in ("periapsis", "apoapsis"):
        orb = (centre().get("s2") or {}).get("orbit") or {}
        dt = time_to_pe(orb)
        if where == "apoapsis":
            dt = (dt + orb["period"] / 2) % orb["period"]
        if dt > 60:
            skip_in_ts(dt)
            fly(PROBE)
        s2.wait_unpacked(40)
        time.sleep(8)
        x = centre()
        l, v = x.get("light") or {}, x.get("vessel") or {}
        expected = l.get("solarLuminosityW") / (4 * math.pi * l.get("vesselToS2M") ** 2) if l.get("solarLuminosityW") and l.get("vesselToS2M") else None
        out[where] = {"light": l, "vessel": {k: v.get(k) for k in ("mainBody", "solarFlux", "directSunlight", "panels", "panelEcPerS", "radius")},
                      "s2TrueAnomalyDeg": ((x.get("s2") or {}).get("orbit") or {}).get("trueAnomalyDeg"), "expectedFlux": expected,
                      "kerbinFluxShare": (v.get("solarFlux") or 0) / 1360.0}
        log("c06." + where, out[where])
        verdict("c06.%s.bodies" % where, l.get("sunSun") == s2s and l.get("integratorSunBody") == s2s and l.get("luminosityStar") == s2s,
                "Sun.sun %s, sunBody %s, luminosity from %s (S2 is %s)" % (l.get("sunSun"), l.get("integratorSunBody"), l.get("luminosityStar"), s2s))
        verdict("c06.%s.flux" % where, expected is not None and rel(v.get("solarFlux"), expected) < 0.02,
                "flux %s W/m2 (L / 4 pi d^2 = %s), %.3g %% of Kerbin's" % (v.get("solarFlux"), expected, 100 * (v.get("solarFlux") or 0) / 1360.0))
        verdict("c06.%s.direction" % where, (l.get("angleToS2Deg") is not None and l["angleToS2Deg"] < 1.0),
                "scene light %.3f deg off the direction to S2 (%.1f deg off the black hole)" % (num(l.get("angleToS2Deg")), num(l.get("angleToBlackHoleDeg"))))
        record("c06.%s.panels" % where, "%s panels, %s EC/s, direct sunlight %s" % (v.get("panels"), v.get("panelEcPerS"), v.get("directSunlight")))
        r = call("/centre/look", {"target": "s2", "distance": 25})
        log("c06.%s.look" % where, r)
        shot("c06-%s-toward-s2" % where, wait=2)
    call("/map", {"on": "true"}); time.sleep(3)
    camera(s2s, radii=8, heading=30, pitch=10)
    time.sleep(2)
    verdict("c06.mapLight", (centre().get("light") or {}).get("mapLight") == s2s, centre().get("light"))
    shot("c06-map-s2-8R", wait=2)
    camera(s2s, radii=60, heading=30, pitch=10)
    shot("c06-map-s2-60R", wait=2)
    call("/map", {"on": "false"}); time.sleep(2)
    log("c06", out)
    errs_check("c06.noExceptions", mark)


def c03():
    guard()
    c = load_centre()
    mark = ksp.mark("ds8-c03")
    fly(TRAV)
    cases = (("1e5", 2.18e12, 4.5e13, 180.0, 1e5), ("1e6", 8.24e12, 4.5e13, 0.0, 1e6), ("1.5e7", 4.33e10, 4.5e13, 0.0, 1.5e7))
    for tag, rp, ra, mna, want in cases:
        t = teleport_ellipse(rp, ra, mna)
        rows = sample(5, 2.0)
        log("c03.%s.samples" % tag, rows)
        v0, v1 = rows[0], rows[-1]
        parts = {r.get("parts") for r in rows}
        verdict("c03.%s.speed" % tag, all(r.get("mainBody") == bh_slot(c) for r in rows) and rel(v0.get("speed"), want) < 0.03,
                "speed %s m/s (%.3g %% c), around %s" % (v0.get("speed"), 100 * (v0.get("speed") or 0) / C, v0.get("mainBody")))
        verdict("c03.%s.attached" % tag, len(parts) == 1 and v0.get("packed") is False, "parts %s, packed %s" % (parts, v0.get("packed")))
        verdict("c03.%s.steady" % tag, all(r.get("finite") for r in rows) and rel(v1.get("sma"), v0.get("sma")) < 1e-4 and abs((v1.get("ecc") or 0) - (v0.get("ecc") or 0)) < 1e-5,
                "sma %s -> %s, ecc %s -> %s over 10 s" % (v0.get("sma"), v1.get("sma"), v0.get("ecc"), v1.get("ecc")))
        q = tp("quicksave", {"name": "ds8-" + tag})
        log("c03.%s.quicksave" % tag, q)
        if q.get("ok") is False:
            verdict("c03.%s.save" % tag, False, q)
            continue
        before = vessel()
        f = tp("f9", {"name": "ds8-" + tag})
        log("c03.%s.f9" % tag, f)
        time.sleep(15)
        s2.wait_unpacked(60)
        time.sleep(3)
        after = vessel()
        # Off rails the orbit drifts a little (the integrator at this speed and pull): the reload may differ by that drift over
        # the ~20 s between the readings, not more.
        drift = rel(v1.get("sma"), v0.get("sma")) / 8.0
        tol = max(1e-6, 3 * 20 * drift)
        verdict("c03.%s.reload" % tag, after.get("mainBody") == before.get("mainBody") and rel(after.get("sma"), before.get("sma")) < tol
                and abs((after.get("ecc") or 0) - (before.get("ecc") or 0)) < max(1e-7, tol) and after.get("parts") == before.get("parts"),
                "sma %s -> %s (%.2g, allowed %.2g: off-rails drift %.2g per s), ecc %s -> %s, parts %s -> %s" %
                (before.get("sma"), after.get("sma"), rel(after.get("sma"), before.get("sma")), tol, drift, before.get("ecc"), after.get("ecc"),
                 before.get("parts"), after.get("parts")))
    errs_check("c03.noExceptions", mark)


def c04():
    guard()
    c = load_centre()
    slot = bh_slot(c)
    mark = ksp.mark("ds8-c04")
    fly(TRAV)
    teleport_ellipse(1e7, 4.5e13, 180.0)
    v = vessel()
    log("c04.start", v)
    n = tp("node", {"dv": "0,0,15000", "dtS": 600, "clear": "true", "keep": "true", "force": "true"})
    log("c04.node", n)
    time.sleep(3)
    u = call("/travel/ui")
    log("c04.nodes", {"nodes": u.get("nodes"), "patches": u.get("patches")})
    pe = None
    for node in u.get("nodes") or []:
        for after in node.get("after") or []:
            if after.get("body") == slot and after.get("peR") is not None:
                pe = after["peR"]
                break
    record("c04.node", "15 km/s prograde at 4.5e13 m: periapsis after the node %s m (%.1f radii); want about 4.6e10 m" % (pe, (pe or 0) / RADIUS))
    if pe is not None:
        verdict("c04.periapsis", 3e10 < pe < 7e10, "periapsis %s m = %.1f radii" % (pe, pe / RADIUS))
    call("/map", {"on": "true"}); time.sleep(4)
    shot("c04-map-plunge-node", wait=2)
    call("/map", {"on": "false"}); time.sleep(2)
    tp("node", {"dv": "0,0,0", "clear": "true"})
    # The post-burn orbit, 2e5 s before periapsis, warped through it.
    teleport_ellipse(4.6e10, 4.5e13, 359.763)
    v0 = vessel()
    log("c04.before", v0)
    rows, rmin = [], float("inf")
    ksp.warp(index=6)
    t0 = time.time()
    while time.time() - t0 < 45:
        v = vessel()
        rows.append({k: v.get(k) for k in ("radius", "speed", "trueAnomalyDeg", "sma", "ecc", "finite", "mainBody")})
        rmin = min(rmin, v.get("radius") or rmin)
        time.sleep(1.5)
    ksp.warp(stop=True); time.sleep(3)
    v1 = vessel()
    log("c04.warp", {"rows": rows, "after": v1})
    verdict("c04.through", (v1.get("trueAnomalyDeg") or -1) > 0 and v1.get("mainBody") == slot and all(r.get("finite") for r in rows),
            "past periapsis (true anomaly %s deg), nearest sampled %.3g m (%.1f radii), speed there up to %.3g m/s" %
            (v1.get("trueAnomalyDeg"), rmin, rmin / RADIUS, max(r.get("speed") or 0 for r in rows)))
    verdict("c04.orbitKept", rel(v1.get("sma"), v0.get("sma")) < 1e-6 and abs((v1.get("ecc") or 0) - (v0.get("ecc") or 0)) < 1e-7,
            "sma %s -> %s, ecc %s -> %s" % (v0.get("sma"), v1.get("sma"), v0.get("ecc"), v1.get("ecc")))
    errs_check("c04.noExceptions", mark)


def c02():
    guard()
    c = load_centre()
    slot = bh_slot(c)
    mark = ksp.mark("ds8-c02")
    fly(PROBE)
    teleport_ellipse(1e6, 0.8 * SOI, 180.0)
    v0 = vessel()
    log("c02.start", v0)
    verdict("c02.startFinite", v0.get("finite") and v0.get("mainBody") == slot, "a %s, e %s, at %s m" % (v0.get("sma"), v0.get("ecc"), v0.get("radius")))
    ksp.warp(index=7); time.sleep(8)
    v1 = vessel()
    ksp.warp(stop=True); time.sleep(2)
    verdict("c02.warpFinite", v1.get("finite") and rel(v1.get("sma"), v0.get("sma")) < 1e-6, "after 8 s at 100 000x: a %s, e %s, r %s" % (v1.get("sma"), v1.get("ecc"), v1.get("radius")))
    # The last 2e4 s before periapsis (impact about 70 s before it), then 100 000x.
    o = {"ecc": v1["ecc"], "trueAnomalyDeg": v1["trueAnomalyDeg"], "period": 2 * math.pi * math.sqrt(v1["sma"] ** 3 / GM)}
    dt = time_to_pe(o) - 2e4
    skip_in_ts(dt)
    fly(PROBE)
    s2.wait_unpacked(40)
    v2 = vessel()
    log("c02.near", v2)
    rows = []
    ksp.warp(index=7)
    t0 = time.time()
    gone = False
    while time.time() - t0 < 40:
        try:
            v = vessel()
        except Exception as e:
            v = {"error": str(e)}
        if not v or v.get("name") != PROBE:
            gone = True
        rows.append({k: v.get(k) for k in ("name", "radius", "speed", "trueAnomalyDeg", "finite", "situation", "mainBody")} if v else {})
        if gone:
            break
        time.sleep(1)
    try:
        ksp.warp(stop=True)
    except Exception:
        pass
    time.sleep(3)
    log("c02.fall", rows)
    text = ksp.log_since(mark)
    crash_lines = [x.strip()[:200] for x in text.splitlines() if "crashed through terrain on " + slot in x or ("Exploded" in x and PROBE in x)]
    unpacks = [x.strip()[:120] for x in text.splitlines() if ("Unpacking " + PROBE) in x or ("Packing " + PROBE) in x]
    crashed = any("crashed through terrain" in x for x in crash_lines)
    # The last readings before the crash (the readout stops changing once the vessel is destroyed).
    alive = [r for r in rows if r.get("radius") is not None]
    last = alive[-1] if alive else {}
    passed = any((r.get("trueAnomalyDeg") or -1) > 0 for r in rows[1:])
    record("c02.outcome", "%s; %d samples, last r %s m (%.4g m from the radius) at %s m/s (%.3g %% c); stock's warp: %s" %
           ("crashed" if crashed else "stepped through the body" if passed else "not resolved", len(rows), last.get("radius"),
            (last.get("radius") or 0) - RADIUS, last.get("speed"), 100 * (last.get("speed") or 0) / C, unpacks[-3:]))
    log("c02.crashLines", crash_lines)
    verdict("c02.crashed", crashed and not passed and (last.get("radius") or 0) > RADIUS - 2 * 0.02 * (last.get("speed") or 0),
            "crash at the radius at 100 000x: %s" % (crash_lines[:2] or ("passed through" if passed else "not resolved")))
    verdict("c02.noNaN", all(r.get("finite") is not False for r in rows), "finite in every sample")
    errs_check("c02.noExceptions", mark)


def c08():
    guard()
    c = load_centre()
    slot = bh_slot(c)
    mark = ksp.mark("ds8-c08")
    fly(TRAV)
    s2.kerbin_orbit()
    s2.to_ts(save=True)
    fly(TRAV)
    p = s2.plan(CENTRE, how="Jump")
    log("c08.plan", p)
    st = call("/travel/start", {})
    log("c08.start", st)
    t = s2.wait_trip(300)
    log("c08.trip", t.get("last"))
    s2.wait_unpacked(60); time.sleep(4)
    v = vessel()
    log("c08.arrival", v)
    verdict("c08.arrived", (t.get("last") or {}).get("state") == "arrived" and v.get("mainBody") == slot, "state %s, around %s" % ((t.get("last") or {}).get("state"), v.get("mainBody")))
    verdict("c08.periapsis", rel(v.get("peR"), 10 * RADIUS) < 0.05, "periapsis %s m = %.2f radii (rule: 10)" % (v.get("peR"), (v.get("peR") or 0) / RADIUS))
    record("c08.entry", "radius %s m (entry 2e11), speed %s m/s = %.2f %% c, ecc %s" % (v.get("radius"), v.get("speed"), 100 * (v.get("speed") or 0) / C, v.get("ecc")))
    shot("c08-arrival-flight", wait=2)
    call("/map", {"on": "true"}); time.sleep(4)
    shot("c08-arrival-map", wait=2)
    call("/map", {"on": "false"}); time.sleep(2)
    # Out of the SOI later: skip (on rails, Tracking Station) to 1e6 s before the SOI crossing, then 100 000x across it.
    dt = time_to_radius(v, SOI)
    log("c08.exitPlan", {"dtToSoi": dt, "sma": v.get("sma"), "ecc": v.get("ecc"), "apR": v.get("apR")})
    if dt is None:
        verdict("c08.leftSoi", False, "the arrival orbit never leaves the SOI (a %s, e %s, apoapsis %s)" % (v.get("sma"), v.get("ecc"), v.get("apR")))
        errs_check("c08.noExceptions", mark)
        return
    if dt > 1.2e6:
        skip_in_ts(dt - 1e6)
        fly(TRAV)
        s2.wait_unpacked(40)
    ksp.warp(index=7)
    t0 = time.time()
    while time.time() - t0 < 60 and vessel().get("mainBody") == slot:
        time.sleep(2)
    ksp.warp(stop=True); time.sleep(4)
    v2 = vessel()
    log("c08.left", v2)
    verdict("c08.leftSoi", v2.get("mainBody") != slot and v2.get("finite"), "now around %s, r %s, finite %s" % (v2.get("mainBody"), v2.get("radius"), v2.get("finite")))
    errs_check("c08.noExceptions", mark)


def nosing():
    guard()
    c = load_centre()
    slot = bh_slot(c)
    mark = ksp.mark("ds8-nosing")
    looks = c.get("looks") or {}
    verdict("nosing.absent", looks.get("singularityPresent") is False, looks)
    for look in ("eye", "photo"):
        call("/deepsky/blackholes/settings", {"photoLook": "true" if look == "photo" else "false"})
        # The ring is built at re-skin: load another system and the centre again.
        s2.to_ts()
        pg("/materialize", {"star": s2.L, "group": 0}); time.sleep(10)
        pg("/materialize", {"star": CENTRE, "group": 0}); time.sleep(12)
        c = centre()
        lk = c.get("looks") or {}
        verdict("nosing.%s.ring" % look, lk.get("disc") == "centre-" + look and lk.get("discShown") is True, lk)
        for dist, tag in ((1e12, "1e12"), (3e11, "3e11")):
            camera(slot, radii=dist / RADIUS, heading=30, pitch=14)
            shot("nosing-%s-%s" % (look, tag), wait=3)
    call("/deepsky/blackholes/settings", {"photoLook": "false"})
    quiet_view(hide_ui=True)
    flare_views("nosing", slot, flight=False, mults=(0.0, 0.3, 0.385, 0.45, 1.0))  # the black body is 1/2.6 of the lensed shadow
    show_ui()
    errs_check("nosing.noExceptions", mark)


def flare_reading():
    return call("/centre/flare")


def flare_views(key, slot, flight, mults=(0.0, 0.5, 1.0, 1.3, 3.0, 8.0)):
    """S2 behind the black hole at several offsets: the flare's reading, and a before (flare as stock draws it) / after pair."""
    dl = FLARE_DISTANCE
    shadow_lensed = math.degrees(math.asin(2.598 * RADIUS / dl))
    out = {}
    for mult in mults:
        beta = mult * shadow_lensed
        tag = "%s-%s-%sx" % (key, "flight" if flight else "map", ("%g" % mult).replace(".", "p"))
        if flight:
            st = call("/centre/behind", {"mode": "flight", "distanceM": dl, "betaDeg": beta})
            tp("teleport", {"shape": "state", "body": st["body"], "px": st["px"], "py": st["py"], "pz": st["pz"],
                            "vx": st["vx"], "vy": st["vy"], "vz": st["vz"], "watchS": 5})
            s2.wait_unpacked(40); time.sleep(2)
            call("/centre/look", {"target": "bh", "distance": 60, "offsetDeg": 12})
        else:
            st = call("/centre/behind", {"mode": "map", "distanceM": dl, "betaDeg": beta})
        time.sleep(3)
        call("/centre/flare", {"enabled": "false"}); time.sleep(1.5)
        before = flare_reading()
        shot(tag + "-before", wait=1)
        call("/centre/flare", {"enabled": "true"}); time.sleep(1.5)
        after = flare_reading()
        shot(tag + "-after", wait=1)
        out[tag] = {"behind": st, "before": before, "after": after}
        last = after.get("last") or {}
        record(key + ".flare." + tag, "S2 %.2f deg off the hole (asked %.2f), shadow %.2f deg, Einstein %.2f deg: image at %.2f deg, fade %.3f, "
               "magnification %.2f, brightness %.3g -> %.3g; shots/%s-before.png, -after.png" %
               (num(last.get("betaDeg")), beta, num(last.get("shadowDeg")), num(last.get("einsteinDeg")), num(last.get("imageDeg")),
                num(last.get("fade")), num(last.get("magnification")), num(before.get("brightness")), num(after.get("brightness")), tag))
    log(key + ".flare." + ("flight" if flight else "map"), out)
    return out


FLARE_DISTANCE = 2e11


def flare():
    """The owner's report (2026-12-09): the light star's flare drawn over a black hole. Map view (Tracking Station), then flight."""
    guard()
    c = load_centre()
    slot = bh_slot(c)
    mark = ksp.mark("ds8-flare")
    quiet_view(hide_ui=True)
    call("/deepsky/blackholes/settings", {"lensing": "true", "photoLook": "false"})
    camera(slot, radii=FLARE_DISTANCE / RADIUS)
    wait_for(bh_status, lambda d: sing_entry(slot, d).get("attached"), timeout=30)
    out = flare_views("flare", slot, flight=False)
    rows = {k: (v["after"].get("last") or {}) for k, v in out.items()}
    behind = [r for k, r in rows.items() if r and r.get("betaDeg", 99) < 0.5 * r.get("shadowDeg", 0)]
    verdict("flare.map.reading", bool(rows) and all(r for r in rows.values()), "a reading at every offset: %s" % sorted(rows))
    verdict("flare.map.behindMoved", all(r.get("lensed") and r.get("imageDeg", 0) > r.get("shadowDeg", 99) for r in behind),
            [(round(r.get("betaDeg", 0), 2), round(r.get("imageDeg", 0), 2)) for r in behind])
    show_ui()
    fly(TRAV)
    quiet_view(hide_ui=True)
    flare_views("flare", slot, flight=True)
    show_ui()
    errs_check("flare.noExceptions", mark)


if __name__ == "__main__":
    for case in CASES:
        print("== " + case, flush=True)
        globals()[case]()
