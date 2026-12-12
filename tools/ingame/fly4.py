"""Flying plan step 4 in game (docs/flying-plan.md): unloaded destinations. Flight records, the approach guard (FD7, FD12,
FD22), the kept-group warning (FD8), targets for empty positions, re-anchor in deep space (FD18), drifters.

Runs on its own install (KAB_KSP_DIR, e.g. Fly-2) with a dev build of branch flying-step4 (the /fly4 routes and the dev
drive: a real velocity at drive speed until step 5 brings real drives). Save: pgfly4, a fresh copy of the install's pgfly
made by `setup` (L in slot group 0, group 1 empty, the home probe P4T2-home in a Kerbin orbit). Never the owner's saves.

Cases, in order (each starts where the one before left the ship):
  setup      copy pgfly to pgfly4, load it, group 1 emptied
  point      P4T2-home put in the gap beside Kerbol; destination G; the Travel tab's Fly there card; "Point at target":
             the record, the empty-point target, G loaded at once into the free group, the target then on G's body
  ts         Tracking Station: the ship listed "Near Kerbol"; a parked vessel's Fly note names the ship flying to G when
             its load would replace G (FD8); back to the ship
  cruise1    the dev drive at 30 c toward G at 100,000x: the guard asleep while far; stopped at about 2 ly
  replace    another system loaded into G's group mid-flight: the warning before names the ship, the notice after too; the
             target goes back to the empty point; since step 5 the load turns the drive off first (FD13), and the case
             engages it again
  savereload a save mid-flight and its load (Tracking Station: the ship "Near ..."), then flying it again: the record, the
             drive still engaged at 30 c, the target set again, the map marker drawn
  cruise2    on at 100,000x: the guard throttles, G loads at the approach radius, the reload moves the root to G
  arrive     the drive again (keeping 100 km/s): the guard stops at G's SOI edge; stock's SOI entry; the record cleared
  glide      stock's one-second warp glide down to 50x with a drive engaged at 30 c: the guard cuts it, stops at the SOI edge
  overshoot  a record to an unloaded star and the ship put inside its SOI: the star loaded, the ship converted into its frame
  deepspace  the ship 2 ly from any star: "Re-anchor here" offered and pressed; the root on the ship, its place kept
  formation  2 ly out again, a second ship 60 m away: the automatic re-anchor, then the pair's distance kept across warp
Results in PG_TEST_OUT (fly4.json, shots/).
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "fly4"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "fly4.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, call = s2.log, s2.verdict, s2.call
ksp, pg = s2.ksp, s2.pg
R = s2.R

SAVE, SOURCE = "pgfly4", "pgfly"
s2.SAVE = SAVE
L, G = s2.L, s2.G
X = s2.S("420.0.0/1496")
SPARE = [X, s2.S("420.0.0/3"), s2.S("420.0.0/5"), s2.S("420.0.0/7")]
SHIP, PARTNER = "P4T2-home", "P4T4-partner"
LY = 9.4607304725808e15
C = 299792458.0
SOI = 4e12
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or SAVE])


s2.guard = guard


def f4():
    return call("/fly4")


def shot(name, wait=1.5):
    time.sleep(wait)
    path = os.path.join(OUT, "shots", name + ".png")
    try:
        ksp.screenshot(path, width=1024)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)
    return path


def mark(tag):
    return ksp.mark("fly4-" + tag)


KNOWN = ("PQ.GetRightmostCornerPQ", "PQS Kerbin: Restarted")   # S-1: stock quad collapse after a test teleport (p3/p4 results)


def no_errors(key, m):
    raw = s2.errors_since(m)
    errs = [e for e in raw if ("Exception" in e or e.startswith("[EXC") or e.startswith("[ERR") or "NaN" in e or "Infinity" in e)
            and not any(k in e for k in KNOWN) and not e.startswith("UnityEngine.") and not e.startswith("ModuleManager.")]
    known = [e for e in raw if any(k in e for k in KNOWN)]
    if known:
        log(key + ".knownStockPqs", known[:2])
    verdict(key + ".noExceptions", not errs, errs[:5])
    return errs


def wait(pred, timeout, every=1.0):
    t0, last = time.time(), None
    while time.time() - t0 < timeout:
        try:
            last = f4()
            if pred(last):
                return last, round(time.time() - t0, 1)
        except Exception as e:
            last = {"error": str(e)}
        time.sleep(every)
    return last, None


def in_flight(st):
    return st.get("scene") == "FLIGHT" and (st.get("active") or {}).get("packed") is False


def groups(st=None):
    return (st or f4()).get("groups") or []


def rec(st):
    return st.get("record") or {}


def ui(**body):
    return call("/travel/ui", body or None, method="POST" if body else None)


def fly_ship(name=SHIP):
    for attempt in range(3):
        try:
            return s2.fly(name)
        except Exception as e:
            print("fly %s failed (%s); retrying" % (name, e), flush=True)
            time.sleep(10)
    return s2.fly(name)


def ensure_flying():
    st = f4()
    if not in_flight(st) or (st.get("active") or {}).get("name") != SHIP:
        fly_ship()
        st, _ = wait(in_flight, 60)
    return st


# ------------------------------------------------------------------ cases

def setup():
    st = ksp.state()
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    saves = os.path.join(ksp.root, "saves")
    a, b = os.path.join(saves, SOURCE), os.path.join(saves, SAVE)
    if os.path.isdir(b):
        shutil.rmtree(b)
    shutil.copytree(a, b, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*", "Backup*", "p4-*", "p4s4-*", "pg-f9*"))
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(10)
    guard()
    st = f4()
    log("setup.groups", groups(st))
    if groups(st)[0] != L:
        # The source save is shared with fly2.py; a fly2 run stopped part-way leaves another system in group 0.
        lo = call("/gmap/load", {"star": L, "group": 0})
        log("setup.loadL", lo)
        time.sleep(3)
        st = f4()
    if len(groups(st)) > 1 and groups(st)[1]:
        u = call("/gmap/unload", {"group": 1})
        log("setup.unload1", u)
        st = f4()
    pid, where = s2.find(SHIP)
    verdict("setup.ready", groups(st)[0] == L and not (groups(st)[1:] or [None])[0] and where == "flight",
            {"groups": groups(st), "ship": where, "records": st.get("records")})
    ksp.save("persistent")


def point():
    m = mark("point")
    fly_ship()
    call("/fly4/reset", {})
    p = call("/fly4/place", {"star": "home", "distanceM": 6e12})
    log("point.place", p)
    st, _ = wait(in_flight, 30)
    verdict("point.inGap", (st.get("active") or {}).get("mainBody") == "PGOrigin", st.get("active"))
    call("/nav", {"destination": G})
    ui(open="true"); time.sleep(2.5)
    u = ui()
    fly = (u.get("panel") or {}).get("fly") or {}
    caps = [b.get("caption") for b in u.get("buttons") or []]
    log("point.card", {"fly": fly, "buttons": caps})
    verdict("point.cardOffers", "Point at target" in caps and fly.get("free") is True and "free" in (fly.get("loadLine") or ""), fly.get("loadLine"))
    shot("point-1-card")
    r = ui(click="Point at target")
    st = f4()
    log("point.after", {"record": st.get("record"), "target": st.get("target"), "flyLoading": st.get("flyLoading"), "records": st.get("records")})
    verdict("point.record", rec(st).get("star") == G, st.get("records"))
    verdict("point.emptyTarget", (st.get("target") or {}).get("isStarTarget") is True or (st.get("target") or {}).get("type") == "CelestialBody",
            st.get("target"))
    st, took = wait(lambda s: rec(s).get("loaded") is True, 90)
    verdict("point.loadedAtOnce", took is not None and G in groups(st), {"took": took, "groups": groups(st)})
    st, took2 = wait(lambda s: (s.get("target") or {}).get("type") == "CelestialBody", 10)
    verdict("point.targetOnBody", took2 is not None, st.get("target"))
    shot("point-2-loaded")
    ui(open="false")
    no_errors("point", m)


def ts():
    m = mark("ts")
    ksp.save("persistent")
    s2.to_ts(save=True); time.sleep(4)
    lst = call("/ts-list")
    rows = [r for r in lst.get("rows") or [] if r.get("kind") == "Vessel" and r.get("name") == SHIP]
    log("ts.shipRow", rows)
    verdict("ts.nearKerbol", rows and str(rows[0].get("body", "")).startswith("Near ") and "deep space" in str(rows[0].get("status")),
            rows[:1])
    parked = [p for p in (s2.galaxy().get("parked") or []) if p.get("system") not in (L, G)]
    if parked:
        st = f4()
        gG = groups(st).index(G) if G in groups(st) else 1
        call("/gmap/load-group", {"group": gG})
        try:
            call("/ts-list", {"select": parked[0]["pid"]}); time.sleep(1.5)
            note = call("/ts-list").get("infoNote")
        finally:
            call("/gmap/load-group", {"group": "auto"})
        log("ts.flyNote", {"vessel": parked[0].get("name"), "system": parked[0].get("system"), "note": note})
        verdict("ts.keptWarning", note and SHIP + " is flying to" in note, note)
        shot("ts-1-note")
    else:
        verdict("ts.keptWarning", False, "no parked vessel outside L and G")
    no_errors("ts", m)
    fly_ship()
    wait(in_flight, 60)


def cruise1():
    m = mark("cruise1")
    ensure_flying()
    call("/fly4/reset", {})
    # G is about 40 ly from home: the long leg at 300 c, the approach (cruise2) at 30 c.
    d = call("/fly4/drive", {"on": "true", "star": G, "speedC": 300, "aimOffsetM": 2e11})
    log("cruise1.drive", d)
    time.sleep(1.5)
    st0 = f4()
    sp = (st0.get("active") or {}).get("speedMps") or 0
    verdict("cruise1.driveOn", d.get("ok") and abs(sp / (300 * C) - 1) < 0.01 and (st0.get("drive") or {}).get("engaged"), "%.6g m/s" % sp)
    call("/fly4/warp", {"index": 7})
    t0 = time.time()
    st, took = wait(lambda s: (rec(s).get("distanceM") or 9e99) < 3.0 * LY, 240, every=0.5)
    call("/fly4/warp", {"index": 0})
    time.sleep(2)
    call("/fly4/drive", {"on": "true", "star": G, "speedC": 30, "aimOffsetM": 2e11})
    time.sleep(1.5)
    st = f4()
    g0, g1 = st0.get("guard") or {}, st.get("guard") or {}
    checks = (g1.get("checks") or 0) - (g0.get("checks") or 0)
    secs = time.time() - t0
    log("cruise1.far", {"took": took, "distanceLy": (rec(st).get("distanceM") or 0) / LY, "checks": checks, "seconds": secs,
                        "sleeps": g1.get("sleeps"), "stage": g1.get("stage"), "status": g1.get("status")})
    verdict("cruise1.nearG", took is not None and (rec(st).get("distanceM") or 0) > 1.5 * LY, rec(st))
    verdict("cruise1.at30c", abs(((st.get("active") or {}).get("speedMps") or 0) / (30 * C) - 1) < 0.01, (st.get("active") or {}).get("speedMps"))
    verdict("cruise1.guardAsleepWhenFar", checks < secs * 5, "%d checks in %.0f s" % (checks, secs))
    no_errors("cruise1", m)


def replace():
    m = mark("replace")
    st = ensure_flying()
    gs = groups(st)
    gG = gs.index(G) if G in gs else -1
    verdict("replace.GLoaded", gG >= 0, gs)
    call("/gmap/load-group", {"group": gG})
    try:
        rp = call("/fly4/replaces", {"star": X})
        log("replace.before", rp)
        verdict("replace.warnBefore", SHIP + " is flying to" in str(rp.get("replaces")), rp.get("replaces"))
        lo = call("/gmap/load", {"star": X, "group": gG, "split": "true"})
        log("replace.load", lo)
        st, took = wait(lambda s: len(groups(s)) > gG and groups(s)[gG] == X and not s.get("reload", {}).get("busy"), 90)
    finally:
        call("/gmap/load-group", {"group": "auto"})
    time.sleep(2)
    st = f4()
    log("replace.after", {"groups": groups(st), "notice": st.get("lastNotice"), "record": st.get("record"), "target": st.get("target")})
    verdict("replace.loaded", took is not None, {"took": took, "groups": groups(st)})
    verdict("replace.warnAfter", SHIP + " is flying to" in str(st.get("lastNotice")), st.get("lastNotice"))
    verdict("replace.recordKept", rec(st).get("star") == G and rec(st).get("loaded") is False, st.get("record"))
    # Flying step 5 (FD13): an in-flight load turns the drives off first. Engaged again at the end of this case for the
    # cases after it.
    verdict("replace.driveOffForLoad", (st.get("drive") or {}).get("engaged") is False, st.get("drive"))
    st, t2 = wait(lambda s: (s.get("target") or {}).get("isStarTarget") is True, 10)
    verdict("replace.targetBackToPoint", t2 is not None, st.get("target"))
    ui(open="true"); time.sleep(2.5)
    u = ui()
    fly = (u.get("panel") or {}).get("fly") or {}
    caps = [b.get("caption") for b in u.get("buttons") or []]
    log("replace.card", {"fly": fly, "buttons": caps})
    verdict("replace.cardLoadNow", "Load now" in caps and "not in KSP" in str(fly.get("loadLine")), fly.get("loadLine"))
    shot("replace-1-card")
    ui(open="false")
    call("/fly4/drive", {"on": "true", "star": G, "speedC": 30, "aimOffsetM": 2e11})
    no_errors("replace", m)


def savereload():
    m = mark("savereload")
    st = ensure_flying()
    before = {"speed": (st.get("active") or {}).get("speedMps"), "dist": rec(st).get("distanceM"), "ut": st.get("ut")}
    ksp.save("fly4-mid")
    s2.scene("TRACKSTATION", save=False); time.sleep(3)
    ksp.load_save(SAVE, scene="TRACKSTATION", file="fly4-mid"); time.sleep(8)
    guard()
    lst = call("/ts-list")
    rows = [r for r in lst.get("rows") or [] if r.get("kind") == "Vessel" and r.get("name") == SHIP]
    log("savereload.tsRow", rows)
    verdict("savereload.tsNear", rows and str(rows[0].get("body", "")).startswith("Near ") and "deep space" in str(rows[0].get("status")), rows[:1])
    shot("savereload-1-ts")
    fly_ship()
    st, _ = wait(in_flight, 60)
    st, t2 = wait(lambda s: (s.get("target") or {}).get("isStarTarget") is True, 15)
    a = st.get("active") or {}
    log("savereload.after", {"before": before, "active": a, "record": st.get("record"), "drive": st.get("drive"), "target": st.get("target"),
                             "anchor": st.get("anchor")})
    verdict("savereload.recordKept", rec(st).get("star") == G, st.get("records"))
    verdict("savereload.driveEngaged", (st.get("drive") or {}).get("engaged") is True and abs((a.get("speedMps") or 0) / (30 * C) - 1) < 0.01,
            {"drive": st.get("drive"), "speed": a.get("speedMps")})
    verdict("savereload.targetSetAgain", t2 is not None and (st.get("target") or {}).get("star") == G, st.get("target"))
    err = (st.get("target") or {}).get("directionErrorRad")
    verdict("savereload.targetDirection", err is not None and err < 1e-5, st.get("target"))   # 0 is a pass
    call("/map", {"on": "true"}); time.sleep(3)
    st = f4()
    log("savereload.marker", st.get("marker"))
    verdict("savereload.markerDrawn", (st.get("marker") or {}).get("drawn") is True and (st.get("marker") or {}).get("star") == G, st.get("marker"))
    shot("savereload-2-marker", wait=0.5)
    call("/map", {"on": "false"}); time.sleep(1)
    no_errors("savereload", m)


def cruise2():
    m = mark("cruise2")
    st = ensure_flying()
    call("/fly4/reset", {})
    if not (st.get("drive") or {}).get("engaged"):
        call("/fly4/drive", {"on": "true", "star": G, "speedC": 30, "aimOffsetM": 2e11})
    r0 = (st.get("reload") or {}).get("count", 0)
    t0 = time.time()
    call("/fly4/warp", {"index": 7})
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s) and s.get("anchorStar") == G, 420, every=1.0)
    st, _ = wait(in_flight, 60)
    gd = st.get("guard") or {}
    log("cruise2.after", {"took": took, "anchor": st.get("anchor"), "record": st.get("record"), "guard": gd, "reload": st.get("reload"),
                          "groups": groups(st)})
    verdict("cruise2.rootOnG", took is not None and st.get("anchorStar") == G, st.get("anchor"))
    verdict("cruise2.GLoaded", G in groups(st), groups(st))
    dist = rec(st).get("distanceM") or 0
    verdict("cruise2.atApproachRadius", SOI < dist <= 10 * SOI * 1.001, "%.4g m from G" % dist)
    verdict("cruise2.stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    ev = gd.get("events") or []
    verdict("cruise2.throttled", any("warp " in e and "->" in e for e in ev) and any("loaded" in e for e in ev), ev[-12:])
    log("cruise2.numbers", {"throttleSeconds": gd.get("throttleSeconds"), "reloadSeconds": (st.get("reload") or {}).get("lastSeconds"),
                            "realSeconds": round(time.time() - t0, 1)})
    shot("cruise2-1-at-G")
    no_errors("cruise2", m)


def root_on_g(tag):
    st = ensure_flying()
    if st.get("anchorStar") != G:
        # Run on its own: G loaded and the root on it first (the approach load, from 6e13 m).
        if G not in groups(st):
            call("/fly4/point", {"star": G})
            wait(lambda s: rec(s).get("loaded") is True, 90)
        r0 = (f4().get("reload") or {}).get("count", 0)
        call("/fly4/place", {"star": G, "distanceM": 6e13, "lateralMps": 2000})
        time.sleep(2)
        call("/fly4/drive", {"on": "true", "star": G, "speedC": 30, "aimOffsetM": 2e11})
        call("/fly4/warp", {"index": 7})
        st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s) and s.get("anchorStar") == G, 180)
        log(tag + ".prep", {"took": took, "anchor": st.get("anchor")})
        time.sleep(3)
    return st


def arrive():
    m = mark("arrive")
    root_on_g("arrive")
    call("/fly4/reset", {})
    d = call("/fly4/drive", {"on": "true", "star": G, "speedC": 30, "keepMps": 1e5, "aimOffsetM": 1.5e12})
    log("arrive.drive", d)
    call("/fly4/warp", {"index": 7})
    st, took = wait(lambda s: (s.get("drive") or {}).get("engaged") is False, 240, every=0.5)
    st = f4()
    gd = st.get("guard") or {}
    dist = rec(st).get("distanceM") or 0
    soi = rec(st).get("soi") or SOI
    log("arrive.stop", {"took": took, "distanceM": dist, "soi": soi, "guard": gd, "speed": (st.get("active") or {}).get("speedMps")})
    if gd.get("trace"):
        with open(os.path.join(OUT, "arrive-trace.txt"), "w") as f:
            f.write("\n".join(gd.get("trace")) + "\n")
    verdict("arrive.stoppedAtSoiEdge", took is not None and soi <= dist <= soi + 10 * 30 * C * 0.04, "%.6g m (SOI %.4g)" % (dist, soi))
    verdict("arrive.stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    verdict("arrive.warp1x", (st.get("warp") or {}).get("index") == 0, st.get("warp"))
    shot("arrive-1-edge")
    # Stock takes the SOI entry with the 100 km/s the drive left.
    call("/fly4/warp", {"index": 5})
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") not in (None, "PGOrigin"), 240, every=1.0)
    call("/fly4/warp", {"index": 0})
    time.sleep(2)
    st = f4()
    log("arrive.entered", {"took": took, "active": st.get("active"), "records": st.get("records"), "cleared": st.get("cleared")})
    verdict("arrive.soiEntry", took is not None, (st.get("active") or {}).get("mainBody"))
    verdict("arrive.recordCleared", not any(r.get("star") == G for r in st.get("records") or []) and any("arrived" in c for c in st.get("cleared") or []),
            st.get("cleared"))
    shot("arrive-2-in-system")
    no_errors("arrive", m)


def glide():
    # Stock lowers warp with a one-second glide (its "orbit event imminent" drop): the index reads 50x at once while the
    # rate falls from 100,000x. Made here on purpose: the drive on (it sets 1x to write its orbit), then in one call
    # 100,000x and stock's kind of drop to 50x, so the glide starts before or right after the guard's first check.
    m = mark("glide")
    root_on_g("glide")
    call("/fly4/drive", {"on": "false"})
    call("/fly4/warp", {"index": 0})
    call("/fly4/reset", {})
    call("/fly4/record", {"star": G})
    p = call("/fly4/place", {"star": G, "distanceM": 4.4e13, "lateralMps": 2000})
    st, _ = wait(in_flight, 60)
    time.sleep(2)
    d = call("/fly4/drive", {"on": "true", "star": G, "speedC": 30, "keepMps": 1e5, "aimOffsetM": 1.5e12})
    w = call("/fly4/warp", {"index": 7, "glideTo": 3})
    log("glide.start", {"place": p, "drive": d, "warp": w})
    st, took = wait(lambda s: (s.get("drive") or {}).get("engaged") is False, 240, every=0.5)
    st = f4()
    gd = st.get("guard") or {}
    dist = rec(st).get("distanceM") or 0
    soi = rec(st).get("soi") or SOI
    ev = gd.get("events") or []
    log("glide.stop", {"took": took, "distanceM": dist, "guard": gd})
    if gd.get("trace"):
        with open(os.path.join(OUT, "glide-trace.txt"), "w") as f:
            f.write("\n".join(gd.get("trace")) + "\n")

    def cut(e):
        # "warp 63000× -> 50×, ..." from the throttle, or "warp gliding down at 63000×; held at #3" from the hold
        try:
            if "gliding down at" in e:
                return float(e.split("gliding down at ")[1].split("×")[0]) > 1000
            if e.split(": ", 1)[1].startswith("warp ") and "× -> " in e:
                a, b = e.split(": ", 1)[1][5:].split("× -> ")
                return float(a) > 1000 and float(b.split("×")[0]) <= 50
        except (IndexError, ValueError):
            return False
        return False
    verdict("glide.cut", any(cut(e) for e in ev), ev[:6])
    verdict("glide.neverRaised", not any("-> 10000×" in e or "-> 100000×" in e or "-> 1000×" in e for e in ev), ev[:6])
    verdict("glide.stoppedAtSoiEdge", took is not None and soi <= dist <= soi + 10 * 30 * C * 0.04, "%.6g m (SOI %.4g)" % (dist, soi))
    verdict("glide.stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    call("/fly4/drive", {"on": "false"})
    call("/fly4/warp", {"index": 0})
    no_errors("glide", m)


def overshoot():
    m = mark("overshoot")
    st = ensure_flying()
    y = next((s for s in SPARE if s not in groups(st)), None)
    call("/fly4/drive", {"on": "false"})   # a drive left on would set its own velocity when the guard stops it
    call("/fly4/reset", {})
    call("/fly4/record", {"star": y})
    r0 = (st.get("reload") or {}).get("count", 0)
    p = call("/fly4/place", {"star": y, "distanceM": 2e12, "lateralMps": 3e4})
    log("overshoot.place", {"star": y, "place": p})
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s), 300)
    st, _ = wait(in_flight, 60)
    time.sleep(2)
    st = f4()
    a = st.get("active") or {}
    log("overshoot.after", {"took": took, "active": a, "groups": groups(st), "anchor": st.get("anchor"), "cleared": st.get("cleared"),
                            "events": (st.get("guard") or {}).get("events")})
    verdict("overshoot.loaded", y in groups(st), groups(st))
    verdict("overshoot.inStarFrame", str(a.get("mainBody", "")).startswith("PGSlot"), a.get("mainBody"))
    verdict("overshoot.placeKept", abs((a.get("fromMainBodyM") or 0) - 2e12) < 1e9, "%.6g m from the star" % (a.get("fromMainBodyM") or 0))
    verdict("overshoot.speedKept", abs((a.get("speedMps") or 0) - 3e4) < 500, a.get("speedMps"))
    verdict("overshoot.recordCleared", not any(r.get("star") == y for r in st.get("records") or []), st.get("records"))
    R["overshoot.star"] = y
    shot("overshoot-1")
    no_errors("overshoot", m)


def deepspace():
    m = mark("deepspace")
    st = ensure_flying()
    y = R.get("overshoot.star") or st.get("anchorStar")
    # A ship stopped between stars still moves about the root at the speed it left its system with (km/s); at rest
    # (under 1 m/s) its orbit about the root is radial and rails positions coarsen (recorded as R16).
    p = call("/fly4/place", {"star": y, "distanceM": 2 * LY, "lateralMps": 2000})
    log("deepspace.place", p)
    st, _ = wait(in_flight, 30)
    time.sleep(3)
    st = f4()
    near0 = st.get("nearShown") or {}
    verdict("deepspace.offered", (st.get("reanchor") or {}).get("offered") is True, st.get("reanchor"))
    ui(open="true"); time.sleep(2.5)
    u = ui()
    caps = [b.get("caption") for b in u.get("buttons") or []]
    verdict("deepspace.card", "Re-anchor here" in caps, caps)
    shot("deepspace-1-card")
    r0 = (st.get("reload") or {}).get("count", 0)
    ui(click="Re-anchor here")
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s), 90)
    time.sleep(3)
    st = f4()
    a = st.get("active") or {}
    near1 = st.get("nearShown") or {}
    log("deepspace.after", {"took": took, "anchor": st.get("anchor"), "fromRootM": a.get("fromRootM"), "near0": near0, "near1": near1,
                            "reloadSeconds": (st.get("reload") or {}).get("lastSeconds")})
    verdict("deepspace.rootOnShip", took is not None and st.get("anchorStar") is None and 0.5e13 < (a.get("fromRootM") or 0) < 1.5e13,
            {"anchor": st.get("anchor"), "fromRootM": a.get("fromRootM")})
    # The star and the ship are each placed by an orbit about the root, one of them about 2e16 m out on either side of the
    # re-anchor: orbit math there holds about 1e-14 of the distance (28-100 m seen at 1.9e16 m), not the 4 m double step.
    d0, d1 = near0.get("distanceM") or 0, near1.get("distanceM") or 0
    verdict("deepspace.placeKept", near0.get("id") == near1.get("id") and abs(d0 - d1) < 1e-14 * max(d0, d1),
            "%.1f m change at %.4g m: %s -> %s" % (abs(d0 - d1), d0, near0, near1))
    ui(open="false")
    no_errors("deepspace", m)


def formation():
    m = mark("formation")
    st = ensure_flying()
    y = R.get("overshoot.star")
    call("/fly4/place", {"star": y, "distanceM": 4 * LY, "lateralMps": 2000})
    st, _ = wait(in_flight, 30)
    time.sleep(2)
    st = f4()
    verdict("formation.farAgain", (st.get("reanchor") or {}).get("offered") is True, (st.get("active") or {}).get("fromRootM"))
    r0 = (st.get("reload") or {}).get("count", 0)
    sp = call("/fly4/spawn-copy", {"dx": 60, "name": PARTNER})
    log("formation.spawn", sp)
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s), 120)
    log("formation.auto", {"took": took, "reanchor": st.get("reanchor"), "anchor": st.get("anchor")})
    verdict("formation.autoReanchor", took is not None and "vessel near" in str((st.get("reanchor") or {}).get("lastWhy")), st.get("reanchor"))
    time.sleep(6)
    p1 = call("/fly4/pair", {"name": PARTNER})
    time.sleep(5)
    p2 = call("/fly4/pair", {"name": PARTNER})
    call("/fly4/warp", {"index": 2}); time.sleep(6)
    call("/fly4/warp", {"index": 0}); time.sleep(8)
    p3 = call("/fly4/pair", {"name": PARTNER})
    log("formation.pairs", {"p1": p1, "p2": p2, "p3": p3})
    ok = all(p.get("ok") for p in (p1, p2, p3))
    verdict("formation.nearRoot", ok and (p1.get("fromRootM") or 0) < 1.5e13, p1.get("fromRootM"))
    # R17: the re-anchor carries both ships from orbits about a root 1.9e16 m away, which moves the pair by up to about
    # 10 m (63 -> 53, 58 -> 67, 63 -> 73.5 m seen); the spawn itself lands within a few metres of 60 m.
    verdict("formation.distance", ok and abs((p1.get("worldM") or 0) - 60) < 20, p1.get("worldM"))
    d12 = abs((p2.get("worldM") or 0) - (p1.get("worldM") or 0))
    d13 = abs((p3.get("worldM") or 0) - (p1.get("worldM") or 0))
    verdict("formation.keptAcrossWarp", ok and d12 < 0.01 and d13 < 0.01, "drift %.4g m (5 s), %.4g m (rails and back)" % (d12, d13))
    shot("formation-1")
    no_errors("formation", m)


FUNCS = {"setup": setup, "point": point, "ts": ts, "cruise1": cruise1, "replace": replace, "savereload": savereload, "cruise2": cruise2,
         "arrive": arrive, "glide": glide, "overshoot": overshoot, "deepspace": deepspace, "formation": formation}

if __name__ == "__main__":
    for c in CASES:
        print("=== case", c, flush=True)
        try:
            FUNCS[c]()
        except Exception as e:
            import traceback
            traceback.print_exc()
            verdict(c + ".ran", False, "%s: %s" % (type(e).__name__, e))
        s2.save_results()
    v = R.get("verdicts", {})
    p = sum(1 for x in v.values() if x.get("pass"))
    print("DONE; %d PASS, %d FAIL: %s" % (p, len(v) - p, [k for k, x in v.items() if not x.get("pass")]), flush=True)
