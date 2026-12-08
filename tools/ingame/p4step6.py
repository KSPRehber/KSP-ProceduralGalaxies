"""P4 step 6 in game: the maneuver helpers (docs/p4-plan.md step 6), through the Travel tab's dev routes
(src/ProceduralGalaxies/Dev/TravelRoutes.cs: GET /travel/ui lists the active vessel's maneuver nodes with stock's own
patched-conic prediction after each; POST /travel/ui {open, mode, click, clearNodes, captureNodeOnArrival}).

Save: pgtravel only, set up by `p4step2.py setup`; uses p4step2.py's helpers and its full trip check.

Writes p4step6.json and shots/ to PG_TEST_OUT (default tools/ingame/out/p4step6). Each check prints PASS or FAIL.

Usage: python3 p4step6.py <case> [<case> ...] [--switch-save]
  target   "Arrive at a planet": a jump home -> L aimed at L's first planet, from the tab (Arrive at, Review trip, Engage
           jump): stock's prediction after arrival meets the planet at the closest approach asked for (within 10 %), and the
           capture node is at the planet (circular orbit about it after the node); then home aimed at Kerbin, the same
  depart   cruise to L, the traveller on an 80 km Kerbin orbit: the Departure card's escape burn equals the analytic
           ejection burn (Kerbol left with 1 000 m/s to spare); "Plan departure" makes a prograde node of that size at that
           time, and stock's own prediction after it leaves Kerbin, then Kerbol, on escape orbits. Core's reading of KSP's
           orbit matches stock's position. From a Mun orbit "Leave ... first"; from a circular orbit about the Sun the burn
           to leave it (aimed toward the destination); on an escape orbit from the Sun no burn
  capture  the capture node after a trip in scene (home -> L) and after one by reload (L -> G, loads pinned to group 0):
           retrograde at the arrival's periapsis, the size the Capture card shows, and stock's prediction after it is a
           circular orbit about the star; the tab offers "Plan capture" again once the node is deleted; with the setting off
           (G -> home) no node
"""
import math, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "p4step6"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "p4step6.json")
s2.R = {}
R = s2.R
log, verdict, record, call, tp, travel, active = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.travel, s2.active
ksp = s2.ksp
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]

MU_KERBIN, MU_SUN = 3.5316e12, 1.1723328e18
R_KERBIN_ORBIT = 13_599_840_256
STAR_EXCESS = 1000.0


def ui(**body):
    r = call("/travel/ui", body) if body else call("/travel/ui")
    if body.get("click") and not r.get("clicked"):
        print("click %r refused: %s" % (body["click"], r.get("reason")), flush=True)
    return r

def wait_ui(pred, timeout=20):
    t0, u = time.time(), {}
    while time.time() - t0 < timeout:
        time.sleep(0.7)
        u = ui()
        if pred(u):
            return u
    return u

def panel(u):
    return u.get("panel") or {}

def ejection_dv(r0):
    v_pl = math.sqrt(MU_SUN / R_KERBIN_ORBIT)
    v_inf_p = math.sqrt(STAR_EXCESS ** 2 + 2 * MU_SUN / R_KERBIN_ORBIT) - v_pl
    return math.sqrt(v_inf_p ** 2 + 2 * MU_KERBIN / r0) - math.sqrt(MU_KERBIN / r0)


# ------------------------------------------------------------------ depart

def depart():
    s2.start_position()
    s2.kerbin_orbit(80_000)
    call("/nav", {"destination": s2.L})
    ui(open="true", mode="cruise", clearNodes="true")
    u = wait_ui(lambda u: (panel(u).get("departure") or {}).get("dvMps") is not None, 30)
    d = panel(u).get("departure") or {}
    a = active()
    r0 = (a.get("sma") or 680_000)
    want = ejection_dv(r0)
    log("depart.kerbin", {"departure": d, "sma": r0, "want": want, "elementsCheck": u.get("elementsCheck")})
    verdict("depart.kerbin.dv", d.get("fromPlanet") and d.get("dvMps") is not None and abs(d["dvMps"] - want) < 3,
            "%s m/s (analytic %.1f m/s for a %.0f m orbit)" % (d.get("dvMps"), want, r0))
    aim = d.get("aimErrorDeg")
    verdict("depart.kerbin.aim", aim is not None and aim < 1.0, "asymptote %s deg from Kerbin's motion" % aim)
    ec = u.get("elementsCheck") or {}
    # Positions differ by a turn of the axes below the rotating-frame altitude; the aim depends only on the vessel's position
    # against Kerbin's motion, which any turn of the axes keeps.
    verdict("depart.elementsMatchStock", ec.get("phaseErrorDeg") is not None and ec["phaseErrorDeg"] < 0.05,
            "vessel vs Kerbin's motion: Core %s deg, stock %s deg" % (ec.get("phaseCoreDeg"), ec.get("phaseStockDeg")))
    record("depart.axes", "positions: %s m apart as read, %s m with y and z swapped (radius %s m): stock's axes are turned here" %
           (ec.get("directM"), ec.get("swappedM"), ec.get("radiusM")))
    s2.shot("depart-card")
    r = ui(click="Plan departure")
    u = wait_ui(lambda u: len(u.get("nodes") or []) == 1, 10)
    nodes = u.get("nodes") or []
    n = nodes[0] if nodes else {}
    dv = n.get("dv") or [0, 0, 0]
    log("depart.node", {"click": r.get("clicked"), "nodes": nodes})
    verdict("depart.node", r.get("clicked") == "Plan departure" and len(nodes) == 1 and abs((n.get("dvMag") or 0) - (d.get("dvMps") or 0)) < 1 and
            abs((n.get("ut") or 0) - (d.get("burnUt") or 0)) < 1 and abs(dv[0]) < 1e-6 and abs(dv[1]) < 1e-6 and dv[2] > 0,
            "node %s m/s at %s (wanted %s at %s), dv %s" % (n.get("dvMag"), n.get("ut"), d.get("dvMps"), d.get("burnUt"), dv))
    after = n.get("after") or []
    first = after[0] if after else {}
    sun = next((p for p in after[1:] if p.get("body") == "Sun"), {})
    verdict("depart.stockLeavesKerbin", first.get("body") == "Kerbin" and (first.get("ecc") or 0) > 1 and first.get("transition") == "ESCAPE",
            "after the node: %s" % first)
    verdict("depart.stockLeavesKerbol", (sun.get("ecc") or 0) > 1, "then about the Sun: %s" % (sun or after[1:]))
    verdict("depart.buttonPlanned", "Departure planned" in [b.get("caption") for b in u.get("buttons") or []], "")
    s2.shot("depart-node")
    ui(clearNodes="true")

    # From a moon: no helper.
    tp("teleport", {"shape": "circular", "body": "Mun", "altitudeM": 60_000, "watchS": 5})
    s2.wait_unpacked(30)
    u = wait_ui(lambda u: (panel(u).get("departure") or {}).get("problem"), 15)
    d = panel(u).get("departure") or {}
    verdict("depart.moonRefused", (d.get("problem") or "").startswith("Leave ") and d.get("dvMps") is None, d.get("problem"))

    # About the Sun on a circular orbit: every point costs the same, and the burn is aimed toward the destination.
    tp("teleport", {"shape": "circular", "body": "Sun", "altitudeM": 2e10, "watchS": 5})
    s2.wait_unpacked(30)
    u = wait_ui(lambda u: (panel(u).get("departure") or {}).get("dvMps") is not None and not (panel(u).get("departure") or {}).get("fromPlanet"), 15)
    d = panel(u).get("departure") or {}
    a = active()
    r = a.get("sma") or 2.0e10
    want = math.sqrt(STAR_EXCESS ** 2 + 2 * MU_SUN / r) - math.sqrt(MU_SUN / r)
    log("depart.sun", {"departure": d, "sma": r, "want": want})
    verdict("depart.sun", d.get("dvMps") is not None and abs(d["dvMps"] - want) < 0.01 * want, "%s m/s (circular analytic %.1f)" % (d.get("dvMps"), want))
    record("depart.sun.aim", "asymptote %.2f deg from the destination's direction (only its in-plane part can be met)" % (d.get("aimErrorDeg") or -1))

    # On an escape orbit from the Sun: nothing to plan.
    tp("teleport", {"shape": "escape", "radiusM": 2e10, "periapsisM": 1.5e10, "vInfMps": 8000, "inclinationDeg": 30, "watchS": 5})
    s2.wait_unpacked(30)
    u = wait_ui(lambda u: (panel(u).get("departure") or {}).get("escaping"), 15)
    d = panel(u).get("departure") or {}
    verdict("depart.escapingNoBurn", d.get("escaping") and d.get("dvMps") is None, d)
    s2.shot("depart-escaping")
    ui(open="false")
    call("/nav", {"clear": "true"})
    s2.kerbin_orbit()
    s2.to_ts(save=True)


# ------------------------------------------------------------------ capture

def check_capture(key, star_body_prefix="PGSlot"):
    """After a trip with the setting on: the node, its size against the Capture card, stock's prediction after it."""
    time.sleep(2)
    t = travel()
    last = t.get("last") or {}
    u = wait_ui(lambda u: len(u.get("nodes") or []) == 1 and (panel(u).get("capture") or {}).get("dvMps") is not None, 15)
    nodes = u.get("nodes") or []
    n = nodes[0] if nodes else {}
    c = panel(u).get("capture") or {}
    after = (n.get("after") or [{}])[0]
    log(key + ".capture", {"last": {k: last.get(k) for k in ("captureNode", "captureNodeUt", "captureNodeDvMps", "mode", "kind")}, "nodes": nodes, "card": c})
    verdict(key + ".nodeAdded", last.get("captureNode") == "added" and len(nodes) == 1, "%s; %d nodes" % (last.get("captureNode"), len(nodes)))
    dv = n.get("dv") or [0, 0, 0]
    verdict(key + ".nodeRetrograde", dv[2] < 0 and abs(dv[0]) < 1e-6 and abs(dv[1]) < 1e-6 and abs(-dv[2] - (last.get("captureNodeDvMps") or 0)) < 0.01 and
            abs((n.get("ut") or 0) - (last.get("captureNodeUt") or 0)) < 0.01, "dv %s at %s; logged %s at %s" % (dv, n.get("ut"), last.get("captureNodeDvMps"), last.get("captureNodeUt")))
    verdict(key + ".matchesCard", c.get("dvMps") is not None and abs(c["dvMps"] - (n.get("dvMag") or 0)) < 1 and abs(c.get("burnUt", 0) - (n.get("ut") or 0)) < 1,
            "card %s m/s at %s" % (c.get("dvMps"), c.get("burnUt")))
    verdict(key + ".stockCircular", (after.get("body") or "").startswith(star_body_prefix) and (after.get("ecc") or 1) < 0.01,
            "after the node: %s" % after)
    return u


def capture():
    s2.start_position()
    s2.pin_group0()
    ui(captureNodeOnArrival="true", clearNodes="true")
    try:
        # 1. A trip in scene.
        s2.check_trip("capture.homeToL", s2.L, "Insert", "scene")
        ui(open="true")
        check_capture("capture.homeToL")
        btns = [b.get("caption") for b in ui().get("buttons") or []]
        verdict("capture.cardPlanned", "Capture planned" in btns, btns[:12])
        s2.shot("capture-card")
        # The tab plans it again once deleted.
        ui(clearNodes="true")
        u = wait_ui(lambda u: "Plan capture" in [b.get("caption") for b in u.get("buttons") or []], 10)
        r = ui(click="Plan capture")
        u = wait_ui(lambda u: len(u.get("nodes") or []) == 1, 10)
        n = (u.get("nodes") or [{}])[0]
        after = (n.get("after") or [{}])[0]
        verdict("capture.planAgain", r.get("clicked") == "Plan capture" and (after.get("ecc") or 1) < 0.01, "after the node: %s" % after)
        # 2. A trip by reload: L -> G re-skins the traveller's own group (pinned to group 0).
        ui(clearNodes="true", open="false")
        s2.check_trip("capture.LToG", s2.G, "ReskinInsert", "reload")
        ui(open="true")
        check_capture("capture.LToG")
        # 3. The setting off: no node after G -> home.
        ui(clearNodes="true", captureNodeOnArrival="false", open="false")
        s2.check_trip("capture.GToHome", "kerbol", "Insert", "scene")
        time.sleep(3)
        last = travel().get("last") or {}
        u = ui()
        verdict("capture.settingOff", last.get("captureNode") == "off" and not (u.get("nodes") or []), "%s; %d nodes" % (last.get("captureNode"), len(u.get("nodes") or [])))
    finally:
        ui(captureNodeOnArrival="true", clearNodes="true", open="false")
        s2.unpin()
    s2.kerbin_orbit()
    s2.to_ts(save=True)


# ------------------------------------------------------------------ arrive at a planet

def check_meeting(key, planet):
    """After a trip aimed at `planet`: stock's prediction meets it, at about the closest approach asked for; the capture
    node is at that planet and stock's prediction after it is a circular orbit about it."""
    time.sleep(3)
    last = travel().get("last") or {}
    ap = call("/travel/ui", {"approach": planet, "aroundUt": last.get("targetMeetUt") or 0, "spanS": 2e5}).get("approach") or {}
    record(key + ".kspApproach", "KSP's own orbits: closest %s m at %s (planned meeting %s), SOI %s m, relative speed %s m/s" %
           (ap.get("closestM"), ap.get("atUt"), last.get("targetMeetUt"), ap.get("soiM"), ap.get("relSpeedMps")))
    full = travel().get("last") or {}
    log(key + ".orbits", {"approach": ap, "values": full.get("values"), "arrivalOrbit": full.get("arrivalOrbit")})
    u = wait_ui(lambda u: len(u.get("nodes") or []) == 1, 15)
    patches = u.get("patches") or []
    meet = next((p for p in patches[1:] if p.get("name") == planet), {})
    first = patches[0] if patches else {}
    want = last.get("targetPeriapsisM") or 0
    log(key + ".meeting", {"last": {k: last.get(k) for k in ("target", "targetPeriapsisM", "targetDelayS", "captureNode", "captureBody", "captureNodeDvMps")},
                           "patches": patches, "nodes": u.get("nodes")})
    verdict(key + ".encounter", first.get("transition") == "ENCOUNTER" and bool(meet),
            "first patch %s -> %s; then %s" % (first.get("name"), first.get("transition"), [p.get("name") for p in patches[1:]]))
    pe = meet.get("peR") or 0
    verdict(key + ".closestApproach", want > 0 and abs(pe / want - 1) < 0.10 and pe > (meet.get("radius") or 0),
            "stock's closest approach %.0f m (%.0f m above %s), asked %.0f m" % (pe, pe - (meet.get("radius") or 0), planet, want))
    n = (u.get("nodes") or [{}])[0]
    after = (n.get("after") or [{}])[0]
    verdict(key + ".captureAtPlanet", last.get("captureNode") == "added" and last.get("captureBody") == planet and after.get("name") == planet and
            (after.get("ecc") or 1) < 0.01, "%s at %s; after the node: %s e %s" % (last.get("captureNode"), last.get("captureBody"), after.get("name"), after.get("ecc")))


def target():
    s2.start_position()
    s2.clear_nodes()
    ui(captureNodeOnArrival="true")
    call("/nav", {"destination": s2.L})
    ui(open="true", mode="jump", arriveAt="star")
    u = wait_ui(lambda u: panel(u).get("planets"), 90)
    planets = panel(u).get("planets") or []
    log("target.planets", planets)
    verdict("target.planetsOffered", len(planets) > 0, planets)
    if not planets:
        return
    # Each planet: aimed, or refused with its reason (a planet closer to the star than an arrival may pass cannot be met).
    planet, outcomes = None, {}
    for name in planets:
        ui(arriveAt=name)
        u = wait_ui(lambda u: (panel(u).get("target") == name and panel(u).get("reviewEnabled")) or
                    any(name in r for r in panel(u).get("reasons") or []), 60)
        p = panel(u)
        outcomes[name] = "aimed" if p.get("target") == name else "; ".join(r for r in p.get("reasons") or [] if name in r)
        if planet is None and p.get("target") == name:
            planet = name
    log("target.outcomes", outcomes)
    verdict("target.someAimed", planet is not None and all(v == "aimed" or v for v in outcomes.values()), outcomes)
    if planet is None:
        return
    ui(arriveAt=planet)
    u = wait_ui(lambda u: panel(u).get("target") == planet and panel(u).get("reviewEnabled"), 60)
    p = panel(u)
    f = p.get("fields") or {}
    log("target.tab", p)
    verdict("target.estimate", p.get("target") == planet and f.get("delay", "-") != "-" and f.get("flyby", "-") != "-" and f.get("capture", "-") != "-",
            {k: f.get(k) for k in ("time", "delay", "flyby", "coast", "capture")})
    s2.shot("target-tab")
    r = ui(click="Review trip")
    time.sleep(1.5)
    c = ui().get("confirm") or {}
    verdict("target.confirm", r.get("clicked") and any(("meets " + planet) in l for l in c.get("steps") or []), c.get("steps"))
    s2.shot("target-confirm")
    r = ui(click="Engage jump")
    t = s2.wait_trip(60)
    last = t.get("last") or {}
    verdict("target.arrived", r.get("clicked") and last.get("state") == "arrived" and last.get("target") == planet,
            "%s, aimed at %s" % (last.get("state"), last.get("target")))
    check_meeting("target.L", planet)
    s2.shot("target-arrived")
    # Home, aimed at Kerbin (home bodies come from KSP's own orbits).
    s2.clear_nodes()
    ui(open="false")
    t = s2.plan("kerbol")
    t = call("/travel/plan", {"star": "kerbol", "mode": "jump", "arriveAt": "Kerbin"})
    chk = t.get("check") or {}
    log("target.home.plan", {"canStart": chk.get("canStart"), "reasons": chk.get("reasons"), "target": (chk.get("plan") or {}).get("target")})
    verdict("target.home.gate", chk.get("canStart") and (chk.get("plan") or {}).get("target"), "; ".join(chk.get("reasons") or []))
    r = call("/travel/start", {})
    t = travel() if r.get("state") == "arrived" else s2.wait_trip(60)
    verdict("target.home.arrived", (t.get("last") or {}).get("state") == "arrived" and (t.get("last") or {}).get("target") == "Kerbin",
            (t.get("last") or {}).get("target"))
    check_meeting("target.home", "Kerbin")
    call("/travel/plan", {"star": "kerbol", "mode": "jump", "arriveAt": "star"})
    s2.clear_nodes()
    s2.kerbin_orbit()
    s2.to_ts(save=True)


CASE_FUNCS = {"depart": depart, "capture": capture, "target": target}

if __name__ == "__main__":
    if not CASES or any(c not in CASE_FUNCS for c in CASES):
        print(__doc__)
        sys.exit(2)
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing to run: the loaded save is " + str(st.get("save")) + ". Load pgtravel (or go to the main menu) first.")
    for name in CASES:
        print("=== " + name, flush=True)
        t0 = time.time()
        try:
            CASE_FUNCS[name]()
        except SystemExit:
            raise
        except Exception as e:
            log(name + ".error", repr(e))
            verdict(name + ".ran", False, repr(e))
        R.setdefault("timings", {})[name] = round(time.time() - t0, 1)
        s2.save_results()
    fails_ = [k for k, v in (R.get("verdicts") or {}).items() if not v["pass"]]
    print("DONE; %d FAIL in this run%s" % (len(fails_), (": " + ", ".join(fails_[:20])) if fails_ else ""), flush=True)
